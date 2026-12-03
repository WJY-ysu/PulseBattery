# PulseBattery · 轻量外设电量检测

> **AI 生成声明**
>
> 本项目的代码、文档、构建脚本和安装程序主要由 AI 编程助手生成或辅助生成，并经过人工整理和运行验证。它不是经过专业安全审计的软件，可能存在错误、兼容性问题或安全缺陷。使用前请自行阅读代码并评估风险；作者不对数据丢失、设备异常或其他损失承担责任。

一个面向 Windows 的轻量外设电量检测工具，用来在桌面悬浮窗里查看蓝牙和 2.4G 外设的电量、连接状态和低电量提示。

![PulseBattery 主界面](source/screenshots/main.png)

## 功能

- 蓝牙外设电量：读取 Windows PnP / HFP 电量，断开后不保留旧电量。
- 2.4G 外设：支持 Beken、BY/MCHOSE、Logitech HID++ 和标准 HID 电量。
- 手动扫描：把没有电量通道的 2.4G / 蓝牙设备加入检测范围，只显示在线/离线，电量显示“无法检测”。
- 极简模式：只显示设备名称和电量，支持横排 / 竖排。
- 窗口行为：
  - 最顶层 / 最底层（失焦后沉底）；
  - 图钉锁定窗口位置；
  - 右上角横线折叠到标题栏一行；
  - 右下角拖拽调整大小；
  - 窗口不会被拖出屏幕工作区。
- 低电量在标题栏显示文字提示，不弹气泡。
- 设备显示/隐藏、顺序、窗口位置和大小会保存。
- 手动 OTA：点击检查更新，确认后才下载、校验和替换。
- 单文件绿色运行；安装程序可选安装路径和桌面快捷方式。

## 安装

### 使用安装程序

推荐从 GitHub Releases 下载：

```text
https://github.com/WJY-ysu/PulseBattery/releases/latest
```

当前版本：

```text
PulseBatterySetup-0.1.4.exe
```

仓库根目录也保留了同一个安装包，方便直接看到。

SHA-256：

```text
e661515076447fe0d81bb390a86d329402fee3d9855ffbfe1ce719f1fa603673
```

运行后可以：

- 选择安装位置（选择上级目录即可）；
- 安装时自动创建独立的 `PulseBattery` 子文件夹；
- 选择是否创建桌面快捷方式；
- 选择安装完成后是否启动。

例如选择：

```text
D:\Apps
```

实际安装到：

```text
D:\Apps\PulseBattery
```

如果选择的目录本身已经叫 `PulseBattery`，不会重复嵌套。

默认安装到当前用户目录：

```text
%LOCALAPPDATA%\Programs\PulseBattery
```

默认不需要管理员权限。如果选择 `Program Files` 等受保护目录，需要以管理员身份运行安装程序。

安装程序源代码位于 `source/installer/`，可以自行编译。

安装程序不写注册表；卸载时运行安装目录中的：

```text
UninstallPulseBattery.exe
```

安装界面会显示该文件的完整位置。软件设置页也有“卸载”区域，可以直接看到卸载程序路径并运行。

### 便携运行

自己构建后直接运行：

```text
source\dist\PulseBattery.exe
```

配置、缓存和日志会优先放在 exe 同目录；目录不可写时回退到 `%APPDATA%\PulseBattery`。

## 系统要求

- Windows 10 1903+ / Windows 11，x64
- .NET Framework 4.8（Windows 10 1903 起通常已内置）
- 源码构建需要 Windows 自带的 .NET Framework `csc.exe` 和 Windows SDK 的 `Windows.winmd`

## 支持范围与限制

### 蓝牙

- 优先读取 Windows 设置页同源的 PnP / HFP 电量；
- 连接状态需要由 Windows 驱动和设本身支持；
- 断开连接后会清空电量，不显示上次值；
- 不是所有蓝牙音频设备都会向 Windows 上报电量。

### 2.4G

2.4G 没有统一电量协议。目前明确适配：

- Beken：`1D57:FA60`
- BY / MCHOSE：`41E4:2001`
- Logitech HID++ 电量
- 标准 HID Battery Usage

其他设备可以手动加入检测范围：

- 有可读通道：正常显示电量；
- 没有可读通道：只显示在线/离线，电量显示“无法检测”；
- 程序不会猜测电量，也不会缓存假值。

同样的 VID/PID 也可能因型号、固件不同而使用不同协议，因此不能保证任意 2.4G 设备都能读电量。

## 从源码构建

要求 Windows 10/11 和 .NET Framework 4.8。

```powershell
powershell -ExecutionPolicy Bypass -File .\source\build.ps1
```

产物：

```text
source\dist\PulseBattery.exe
```

构建安装程序：

```powershell
powershell -ExecutionPolicy Bypass -File .\source\installer\build-installer.ps1 -Version 0.1.4
```

产物：

```text
source\installer\PulseBatterySetup-0.1.4.exe
```

安装程序会把 `PulseBattery.exe` 作为内嵌资源打包，因此分发时只需要一个 setup exe。

## 项目结构

仓库根目录只放两个文件和一个源码目录，第一眼就能看到安装程序和说明：

```text
README.md
PulseBatterySetup-0.1.4.exe
source/
  src/            C# 源码（Core / Devices / UI / Updates）
  assets/         图标和 manifest
  docs/OTA.md     OTA / 自建更新源说明
  installer/      安装程序源码和构建脚本
  tools/          更新包生成、签名和图标工具
  build.ps1      构建主程序
  run.ps1        启动调试
  screenshots/   README 截图
  LICENSE
  .gitignore
```

## 手动 OTA

更新只在用户点击“检查更新”时访问 HTTPS manifest，不会后台轮询。

安全边界：

- HTTPS；
- 版本必须更高；
- 文件大小；
- SHA-256；
- 用户确认。

当前没有配置发布者公钥，因此 `Signature` 为空时只做哈希校验。正式分发建议：

1. 给 exe 做 Authenticode 代码签名；
2. 配置 RSA 公钥并对 manifest 签名；
3. 用测试机完整验证升级和回滚。

官方构建默认指向作者维护的更新源；如果你 fork 本项目，请修改 `source/src/Core/Models.cs` 中的 `AppInfo.UpdateManifestUrl`，不要把自己的用户指向别人的服务器。

自建更新源和 Nginx 示例见 [source/docs/OTA.md](source/docs/OTA.md)。

## 隐私

- 不上传设备信息；
- 没有遥测、账号或云端同步；
- 只有手动点击“检查更新”时才会访问更新源；
- 本地配置、缓存和日志都在 exe 同目录或 `%APPDATA%`。

## 已知问题

- exe 和安装程序未做代码签名，分发时可能触发 SmartScreen；
- 2.4G 协议因厂商/型号/固件而异，不能保证所有设备可读；
- 蓝牙电量取决于 Windows 驱动和设备上报能力；
- 没有自动更新；
- 项目没有经过专业安全审计。

## 许可证

MIT License，见 [source/LICENSE](source/LICENSE)。

## AI 生成说明

这个项目从需求、交互、C# 源码、构建脚本、安装程序到文档，主要由 AI 编程助手生成或改写。人工主要做了：

- 运行和界面验证；
- 服务器发布验证；
- 少量兼容性修正和文案整理。

因此请把它当作一个可运行的原型/个人工具，而不是经过审计的生产软件。发现问题欢迎提交 issue 或 PR。
