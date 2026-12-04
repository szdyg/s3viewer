# S3 Viewer

[English](README.md) | **简体中文**

基于 **C# / Avalonia** 的跨平台桌面 S3 管理客户端，支持 Windows、macOS 和 Linux。功能以 `s3browser-ui.exe` 的 S3 管理面为参考重新实现，界面风格参考 [maydotinc/s3-viewer](https://github.com/maydotinc/s3-viewer)。

支持 AWS S3、Cloudflare R2、MinIO、Backblaze B2、Wasabi 以及其他 S3 兼容端点。

## 功能

### 连接与凭证

- 保存、编辑、删除和测试连接。
- 支持 Access Key、Secret Access Key、Session Token。
- 支持自定义 Region、Endpoint、Signature V2/V4、Path-style、HTTP/HTTPS、双栈和 Transfer Acceleration。
- Secret Access Key 和 Session Token 使用当前系统账户的安全存储：Windows **DPAPI**、macOS **Keychain**、Linux **Secret Service/libsecret**。

### 桶与对象

- 列出、创建、删除、筛选和刷新桶。
- 分页浏览对象、文件夹导航、前缀筛选。
- 上传文件/目录、拖放上传、下载选中项或整个前缀。
- 递归复制、移动、重命名和批量删除。
- 生成预签名 URL、归档对象取回、导出 CSV。
- 查看和修改 HTTP 元数据、自定义 Metadata、标签、ACL、Storage Class。
- 管理 Object Lock、Legal Hold、历史版本下载和恢复。

### 高级配置

桶配置编辑器支持读取、创建、更新以及适用时的删除操作：

- ACL、Bucket Policy、Policy Status、Public Access Block、Object Ownership。
- CORS、Lifecycle、Versioning、Default Encryption、Server Access Logging。
- Static Website、Requester Pays、Transfer Acceleration、Object Lock。
- Bucket Tags、Event Notifications、Replication。
- Intelligent-Tiering、Inventory、Metrics、Storage Analytics。

另提供大文件分段复制、传输进度与取消、目录同步，以及未完成 Multipart Upload 的查询和中止。

## 下载与安装

预编译安装包发布在 [Releases](../../releases) 页面。安装包均为自包含，无需另外安装 .NET 运行时。

| 平台 | 安装包 | 安装方式 |
| --- | --- | --- |
| Windows（x64 / arm64） | `S3Viewer-<version>-win-*.exe` | 直接运行，无需安装程序。 |
| macOS（Apple Silicon / Intel） | `S3Viewer-<version>-macos-arm64.dmg` / `-x64.dmg` | 打开 dmg，将 **S3 Viewer** 拖入“应用程序”。 |
| Linux（amd64 / arm64） | `s3viewer_<version>_amd64.deb` / `_arm64.deb` | `sudo apt install ./s3viewer_<version>_amd64.deb` |

说明：

- 安装包未做代码签名。Windows 上 SmartScreen 可能给出警告，请选择“更多信息 → 仍要运行”；macOS 首次打开需右键选择“打开”，或执行 `xattr -cr "/Applications/S3 Viewer.app"`。
- Linux 需安装 `libsecret-tools` 并确保 Secret Service（如 GNOME Keyring 或 KWallet）正在运行，否则无法保存凭证。

推送 `v1.0.0` 这类标签时，GitHub Actions（`.github/workflows/release.yml`）会自动构建并发布 Release。也可以在 Actions 页面手动触发，只生成构建产物而不发布。

## 环境要求

- Windows 10/11、macOS 或 Linux。
- [.NET 10 SDK](https://dotnet.microsoft.com/download)。
- Linux 需要安装 `secret-tool`（通常来自 `libsecret-tools` 包）并运行 Secret Service。
- 一个可访问的 S3 或 S3 兼容服务账户。

应用与测试项目均面向 `net10.0`，凭证保护按平台使用系统安全存储。

## 构建与运行

```powershell
dotnet restore S3Viewer.sln
dotnet build S3Viewer.sln
dotnet run --project src/S3Viewer
```

也可以直接运行构建产物：

```text
src/S3Viewer/bin/Debug/net10.0/
```

## 测试

```powershell
dotnet test tests/S3Viewer.Tests/S3Viewer.Tests.csproj
```

测试覆盖：

- S3 Key、空前缀和本地下载路径安全。
- 系统安全存储边界、凭证加密与解密回读。
- 对象分页、版本化配置和 AWS 常量 JSON 转换。
- 元数据条件更新与 ACL 保留。
- Avalonia XAML 加载、工具栏和表单控件边界对齐。

项目还使用 Avalonia Headless + Skia 进行真实布局渲染测试；在线 S3 读写需要有效的服务账户，不包含在离线单元测试中。

## 使用说明

1. 选择 **Add connection**。
2. 填写连接名称、Region（可留空）、Access Key 和 Secret Access Key。
3. 使用兼容服务时填写完整 Endpoint，例如 `https://s3.example.com`，并按服务要求选择 Path-style。
4. 选择 **Test connection**，成功后保存并连接。
5. 双击桶进入对象列表；双击文件夹进入下一级，双击文件打开属性。

### 高级 JSON 配置

在桶页面选择 **Bucket configuration**：

1. 在左侧选择配置类型。
2. 选择 **Load** 读取当前配置并生成写入请求。
3. 在 **Write request** 中编辑 JSON。
4. 选择 **Save configuration**；支持删除的配置会同时显示删除按钮。

JSON 使用 AWSSDK.S3 请求模型的属性名。保存前会强制绑定当前桶，Intelligent-Tiering、Inventory、Metrics 和 Analytics 还需要 Configuration ID。

例如启用版本控制：

```json
{
  "BucketName": "保存时会被当前桶替换",
  "VersioningConfig": {
    "Status": "Enabled",
    "EnableMfaDelete": false
  }
}
```

> 删除对象、删除桶配置、同步时删除缺失项以及修改 Object Lock 都可能产生不可逆影响，操作前应核对桶和前缀。

## 本地数据

连接配置默认保存在系统本地应用数据目录的 `S3Viewer/connections.json`：

- Windows：`%LOCALAPPDATA%\S3Viewer\connections.json`
- macOS：`~/Library/Application Support/S3Viewer/connections.json`
- Linux：`$XDG_DATA_HOME/S3Viewer/connections.json` 或 `~/.local/share/S3Viewer/connections.json`

Windows 文件中的 Secret Access Key 和 Session Token 为 DPAPI 密文；macOS 和 Linux 文件仅保存 Keychain 或 Secret Service 条目引用，密钥本身保存在系统密钥库中。临时打开的文件写入系统临时目录下的 `S3Viewer` 子目录。

## 项目结构

```text
src/S3Viewer/
  Models/        连接、对象、传输和高级配置模型
  Services/      S3 API、传输、同步、凭证和路径处理
  ViewModels/    浏览、配置和对象属性状态
  Views/         主窗口与各管理对话框
  Styles/        统一视觉和布局规范
tests/S3Viewer.Tests/
```

主要依赖：Avalonia 11.3、AWSSDK.S3 3.7、CommunityToolkit.Mvvm、Newtonsoft.Json。

## 当前边界

- 不包含原程序的 CloudFront、IAM 和 Windows 驱动器挂载功能。
- 不兼容原程序私有的客户端压缩/加密文件格式。
- 在线行为取决于具体服务商实现的 S3 API、账户权限和区域支持情况。

## 授权

本项目采用 [MIT 许可证](LICENSE) 授权。
