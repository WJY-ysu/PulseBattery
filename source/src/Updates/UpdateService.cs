using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace PulseBattery.Core
{
    /// <summary>
    /// 手动 OTA：只在用户点击“检查更新”时访问固定 HTTPS 更新源。
    /// 更新包必须通过 SHA-256 校验；如果配置了发布公钥，还会校验 RSA 签名。
    /// 失败会区分网络/连接问题与服务器/内容问题。
    /// </summary>
    internal static class UpdateService
    {
        // 可选：正式发布时填入 RSA 公钥 XML。为空时仅使用 HTTPS + SHA-256。
        private const string PublicKeyXml = "";
        private const long MaxUpdateBytes = 64L * 1024 * 1024;

        public enum FailureKind
        {
            None,
            Network,
            Server,
            Integrity,
            Configuration,
            Unknown
        }

        public sealed class UpdateManifest
        {
            public string Version { get; set; }
            public string Url { get; set; }
            public string Sha256 { get; set; }
            public string Signature { get; set; }
            public string Notes { get; set; }
            public bool Mandatory { get; set; }
            public long Size { get; set; }
        }

        public sealed class CheckResult
        {
            public bool Available { get; set; }
            public bool Signed { get; set; }
            public FailureKind FailureKind { get; set; }
            public string Message { get; set; }
            public UpdateManifest Manifest { get; set; }
        }

        public sealed class DownloadResult
        {
            public bool Success { get; set; }
            public FailureKind FailureKind { get; set; }
            public string Message { get; set; }
        }

        public static Task<CheckResult> CheckAsync(string manifestUrl, string currentVersion)
        {
            return Task.Factory.StartNew(delegate { return Check(manifestUrl, currentVersion); });
        }

        public static CheckResult Check(string manifestUrl, string currentVersion)
        {
            EnsureTls();
            CheckResult result = new CheckResult();
            result.Message = "";
            try
            {
                if (string.IsNullOrWhiteSpace(manifestUrl))
                {
                    result.FailureKind = FailureKind.Configuration;
                    result.Message = "未配置更新源";
                    return result;
                }
                if (!manifestUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    result.FailureKind = FailureKind.Configuration;
                    result.Message = "更新源必须使用 HTTPS";
                    return result;
                }

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(manifestUrl);
                request.Timeout = 10000;
                request.ReadWriteTimeout = 10000;
                request.UserAgent = AppInfo.ProductName + "/" + AppInfo.Version;
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (WebResponse response = request.GetResponse())
                using (Stream stream = response.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    if (response.ResponseUri != null
                        && !response.ResponseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新源发生了非 HTTPS 重定向");

                    string json = reader.ReadToEnd();
                    if (json.Length > 128 * 1024) throw new InvalidDataException("manifest 过大");
                    UpdateManifest manifest = JsonUtil.Deserialize<UpdateManifest>(json);
                    if (manifest == null || string.IsNullOrEmpty(manifest.Version)
                        || string.IsNullOrEmpty(manifest.Url) || string.IsNullOrEmpty(manifest.Sha256))
                        throw new InvalidDataException("manifest 缺少 Version/Url/Sha256");
                    if (!manifest.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("安装包地址必须使用 HTTPS");
                    if (manifest.Size < 0 || manifest.Size > MaxUpdateBytes)
                        throw new InvalidDataException("安装包大小超出限制");

                    Version remote;
                    Version current;
                    if (!Version.TryParse(manifest.Version, out remote)
                        || !Version.TryParse(currentVersion, out current))
                        throw new InvalidDataException("版本号格式错误");

                    if (remote <= current)
                    {
                        result.Message = "当前已是最新版本";
                        return result;
                    }

                    bool hasPublicKey = !string.IsNullOrEmpty(PublicKeyXml);
                    if (hasPublicKey && !IsSignatureValid(manifest))
                    {
                        result.FailureKind = FailureKind.Server;
                        result.Message = "服务器问题：更新包签名校验失败，已阻止更新";
                        return result;
                    }

                    result.Signed = hasPublicKey;
                    result.Available = true;
                    result.Manifest = manifest;
                    result.Message = "发现新版本 " + manifest.Version;
                    return result;
                }
            }
            catch (WebException ex)
            {
                string message;
                result.FailureKind = DescribeWebException(ex, out message);
                result.Message = message;
                Logger.Warn("OTA 检查失败(" + result.FailureKind + "): " + message);
                return result;
            }
            catch (InvalidDataException ex)
            {
                result.FailureKind = FailureKind.Server;
                result.Message = "服务器问题：" + ex.Message;
                Logger.Warn("OTA manifest 无效: " + ex.Message);
                return result;
            }
            catch (Exception ex)
            {
                result.FailureKind = FailureKind.Unknown;
                result.Message = "检查更新失败：" + ex.Message;
                Logger.Warn("OTA 检查异常: " + ex.Message);
                return result;
            }
        }

        public static DownloadResult DownloadAndVerify(UpdateManifest manifest, string targetPath)
        {
            EnsureTls();
            DownloadResult result = new DownloadResult();
            if (manifest == null)
            {
                result.FailureKind = FailureKind.Server;
                result.Message = "服务器问题：manifest 为空";
                return result;
            }
            if (!string.IsNullOrEmpty(PublicKeyXml) && !IsSignatureValid(manifest))
            {
                result.FailureKind = FailureKind.Server;
                result.Message = "服务器问题：更新包签名校验失败";
                return result;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(manifest.Url);
                request.Timeout = 15000;
                request.ReadWriteTimeout = 30000;
                request.UserAgent = AppInfo.ProductName + "/" + AppInfo.Version;
                request.AllowAutoRedirect = true;
                using (WebResponse response = request.GetResponse())
                {
                    if (response.ResponseUri != null
                        && !response.ResponseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("下载发生了非 HTTPS 重定向");
                    long contentLength = response.ContentLength;
                    if (contentLength > MaxUpdateBytes)
                        throw new InvalidDataException("安装包过大");

                    using (Stream input = response.GetResponseStream())
                    using (FileStream output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[81920];
                        long total = 0;
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += read;
                            if (total > MaxUpdateBytes) throw new InvalidDataException("安装包过大");
                            output.Write(buffer, 0, read);
                        }
                    }
                }

                FileInfo info = new FileInfo(targetPath);
                if (manifest.Size > 0 && info.Length != manifest.Size)
                {
                    result.FailureKind = FailureKind.Server;
                    result.Message = "服务器问题：安装包大小与 manifest 不一致";
                    DeleteQuietly(targetPath);
                    return result;
                }
                string hash = ComputeSha256(targetPath);
                if (!string.Equals(hash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    result.FailureKind = FailureKind.Server;
                    result.Message = "服务器问题：SHA-256 校验失败，文件可能不完整或被替换";
                    DeleteQuietly(targetPath);
                    return result;
                }

                result.Success = true;
                result.Message = "下载并校验完成";
                return result;
            }
            catch (WebException ex)
            {
                string message;
                result.FailureKind = DescribeWebException(ex, out message);
                result.Message = message;
                Logger.Warn("OTA 下载失败(" + result.FailureKind + "): " + message);
                DeleteQuietly(targetPath);
                return result;
            }
            catch (InvalidDataException ex)
            {
                result.FailureKind = FailureKind.Server;
                result.Message = "服务器问题：" + ex.Message;
                DeleteQuietly(targetPath);
                return result;
            }
            catch (Exception ex)
            {
                result.FailureKind = FailureKind.Unknown;
                result.Message = "本地更新失败：" + ex.Message;
                Logger.Warn("OTA 下载异常: " + ex.Message);
                DeleteQuietly(targetPath);
                return result;
            }
        }

        private static void EnsureTls()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch { }
        }

        public static string GetUpdateDirectory()
        {
            string dir = Path.Combine(AppPaths.DataDirectory, "updates");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static FailureKind DescribeWebException(WebException ex, out string message)
        {
            HttpWebResponse response = ex.Response as HttpWebResponse;
            if (response != null)
            {
                int code = (int)response.StatusCode;
                if (code == 404)
                {
                    message = "服务器问题：更新文件不存在（HTTP 404），请检查服务器路径";
                    return FailureKind.Server;
                }
                if (code == 401 || code == 403)
                {
                    message = "服务器问题：更新文件拒绝访问（HTTP " + code + "）";
                    return FailureKind.Server;
                }
                if (code >= 500)
                {
                    message = "服务器问题：服务器返回 HTTP " + code;
                    return FailureKind.Server;
                }
                message = "服务器问题：更新请求返回 HTTP " + code;
                return FailureKind.Server;
            }

            switch (ex.Status)
            {
                case WebExceptionStatus.NameResolutionFailure:
                    message = "网络问题：域名解析失败，请检查网络或 DNS";
                    return FailureKind.Network;
                case WebExceptionStatus.ProxyNameResolutionFailure:
                    message = "网络问题：代理域名解析失败";
                    return FailureKind.Network;
                case WebExceptionStatus.ConnectFailure:
                    message = "网络/连接问题：无法连接更新服务器（也可能是服务器不可达）";
                    return FailureKind.Network;
                case WebExceptionStatus.Timeout:
                    message = "网络问题：连接更新服务器超时";
                    return FailureKind.Network;
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure:
                    message = "服务器/TLS 问题：HTTPS 证书校验失败，请检查证书或系统时间";
                    return FailureKind.Server;
                default:
                    message = "网络问题：" + ex.Message;
                    return FailureKind.Network;
            }
        }

        private static void DeleteQuietly(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        public static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>把内嵌的 updater 释放到临时目录并启动，主程序随后退出。</summary>
        public static void LaunchUpdater(string downloadedExe, string sha256)
        {
            string target = System.Windows.Forms.Application.ExecutablePath;
            string updater = WriteEmbeddedUpdater();
            string backup = target + ".bak";
            string log = Path.Combine(GetUpdateDirectory(), "updater.log");
            string arguments = "--pid " + Process.GetCurrentProcess().Id
                + " --target \"" + target + "\""
                + " --source \"" + downloadedExe + "\""
                + " --sha256 \"" + (sha256 ?? "") + "\""
                + " --backup \"" + backup + "\""
                + " --log \"" + log + "\"";

            ProcessStartInfo start = new ProcessStartInfo();
            start.FileName = updater;
            start.Arguments = arguments;
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.WorkingDirectory = Path.GetDirectoryName(updater);
            Process.Start(start);
        }

        private static string WriteEmbeddedUpdater()
        {
            string dir = GetUpdateDirectory();
            string path = Path.Combine(dir, "PulseBatteryUpdater-" + Process.GetCurrentProcess().Id + ".exe");
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream("PulseBattery.Updater.exe"))
            {
                if (stream == null) throw new InvalidOperationException("内置 updater 资源缺失");
                using (FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                    stream.CopyTo(file);
            }
            return path;
        }

        private static bool IsSignatureValid(UpdateManifest manifest)
        {
            if (string.IsNullOrEmpty(PublicKeyXml) || string.IsNullOrEmpty(manifest.Signature)) return false;
            try
            {
                string payload = (manifest.Version ?? "") + "\n" + (manifest.Url ?? "") + "\n"
                    + (manifest.Sha256 ?? "") + "\n" + manifest.Size.ToString();
                byte[] data = Encoding.UTF8.GetBytes(payload);
                byte[] signature = Convert.FromBase64String(manifest.Signature);
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
                {
                    rsa.FromXmlString(PublicKeyXml);
                    return rsa.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), signature);
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
