# 手动 OTA 升级

当前版本为 `0.1.4`，更新源已固定为：

```text
https://your-domain.example/pulse/manifest.json
```

程序**不会后台自动检查更新**。只有用户在“设置 → 手动检查更新（OTA）”点击“检查更新”时才联网；发现新版本后还会再次询问，确认后才下载、替换、重启。

## 1. 云服务器现状

```text
更新源目录：/var/www/pulse/
manifest  ：https://your-domain.example/pulse/manifest.json
安装包    ：https://your-domain.example/pulse/PulseBattery-<版本>.exe
```

约束：

- 只操作 `/var/www/pulse/`；
- **不要修改** `/var/www/w-j-y`（个人网站目录）；
- **不要修改** nginx 的 `/pulse/` 之外配置；
- 不要把私钥写入仓库或文档；
- `manifest.json` 必须保持 `Cache-Control: no-store`；
- exe 文件名带版本号，避免缓存旧包。

## 2. 发布新版本

1. 修改 `src/Core/Models.cs`：
   ```csharp
   public const string Version = "0.1.2";
   ```
2. 构建：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
   ```
3. 生成发布文件：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\make-update.ps1 `
     -Version 0.1.2 `
     -BaseUrl https://your-domain.example/pulse `
     -Notes "更新说明"
   ```
   产物：
   ```text
   publish\PulseBattery-0.1.2.exe
   publish\manifest.json
   ```
4. 先上传 exe，再上传 manifest：
   ```powershell
   scp publish\PulseBattery-0.1.2.exe root@your-server:/var/www/pulse/
   scp publish\manifest.json          root@your-server:/var/www/pulse/
   ```
5. 服务器校验：
   ```bash
   sha256sum /var/www/pulse/PulseBattery-0.1.2.exe
   curl -sI https://your-domain.example/pulse/manifest.json
   curl -s  https://your-domain.example/pulse/manifest.json
   ```
6. 客户端验证：旧版本设置 → 手动检查更新。

## 3. manifest

```json
{
  "Version": "0.1.2",
  "Url": "https://your-domain.example/pulse/PulseBattery-0.1.2.exe",
  "Sha256": "...",
  "Signature": "",
  "Notes": "更新说明",
  "Mandatory": false,
  "Size": 182272
}
```

`Signature` 当前留空；`make-update.ps1` 会自动写入 SHA-256 和字节数。

## 4. 客户端流程

1. 下载 manifest；
2. 比较版本，必须更高；
3. 显示 `Notes`，用户确认；
4. 下载到 `<exe目录>\updates\`；
5. 校验大小和 SHA-256；
6. 主程序释放内置 `PulseBatteryUpdater.exe`；
7. 主程序退出；
8. updater 等待进程结束，备份 `PulseBattery.exe.bak`，替换并重启。

日志：

```text
<exe目录>\updates\updater.log
```

## 5. 失败分类

客户端会明确区分：

### 网络问题

- 域名解析失败；
- 无法连接服务器 / 连接超时；
- 本机网络或 DNS 异常。

示例：

```text
网络问题：域名解析失败，请检查网络或 DNS
网络/连接问题：无法连接更新服务器（也可能是服务器不可达）
```

### 服务器问题

- HTTP 404：manifest 或 exe 不存在；
- HTTP 401/403：服务器拒绝访问；
- HTTP 5xx：服务器错误；
- manifest JSON 格式错误；
- 文件大小与 manifest 不一致；
- SHA-256 不匹配；
- HTTPS 证书/TLS 校验失败。

示例：

```text
服务器问题：更新文件不存在（HTTP 404），请检查服务器路径
服务器问题：SHA-256 校验失败，文件可能不完整或被替换
服务器/TLS 问题：HTTPS 证书校验失败，请检查证书或系统时间
```

### 本地问题

```text
本地更新失败：对路径 ... 的访问被拒绝
```

说明 exe 所在目录不可写，或 `updates` 目录无法创建。

## 6. 安全边界

当前配置：

- 固定 HTTPS 更新源；
- 版本必须更高；
- 文件大小；
- SHA-256；
- 用户手动确认。

`PublicKeyXml` 为空，所以**没有发布者签名**。这能防止传输损坏和简单篡改，但不能证明发布者身份。正式分发建议：

1. 给 exe 做 Authenticode 代码签名，减少 SmartScreen；
2. 配置 RSA 公钥，发布时对固定 payload 签名；
3. 私钥离线保存；
4. 使用测试机完整走一遍升级和回滚。

签名 payload：

```text
Version + "\n" + Url + "\n" + Sha256 + "\n" + Size
```

## 7. 回滚

- updater 替换前生成 `PulseBattery.exe.bak`；
- 更新失败时会尝试恢复；
- 也可手动把 `.bak` 改回 `PulseBattery.exe`；
- 云端不要把版本号改小来降级，客户端只接受更高版本；
- 保留旧安装包，方便补救。

## 8. 注意

- 目标 exe 所在目录必须可写；放在 `Program Files` 且无权限时会失败；
- 服务器只需要静态文件，不需要后端接口；
- 更新源公开只读是正常做法；
- 个人网站与 OTA 目录独立；不要为了 OTA 改动网站内容或 nginx 其他规则。
