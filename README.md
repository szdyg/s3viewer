# S3 Viewer

**English** | [简体中文](README.zh-CN.md)

A cross-platform desktop S3 management client built with **C# / Avalonia** for Windows, macOS, and Linux. Its S3 management features are reimplemented with reference to `s3browser-ui.exe`, and its UI style is inspired by [maydotinc/s3-viewer](https://github.com/maydotinc/s3-viewer).

Supports AWS S3, Cloudflare R2, MinIO, Backblaze B2, Wasabi, and other S3-compatible endpoints.

## Features

### Connections and Credentials

- Save, edit, delete, and test connections.
- Supports Access Key, Secret Access Key, and Session Token.
- Supports custom Region, Endpoint, Signature V2/V4, Path-style, HTTP/HTTPS, dual-stack, and Transfer Acceleration.
- Secret Access Key and Session Token use the current OS account's secure storage: **DPAPI** on Windows, **Keychain** on macOS, and **Secret Service/libsecret** on Linux.

### Buckets and Objects

- List, create, delete, filter, and refresh buckets.
- Browse objects with pagination, navigate folders, and filter by prefix.
- Upload files/directories, upload by drag and drop, and download selected items or entire prefixes.
- Recursively copy, move, rename, and delete items in bulk.
- Generate presigned URLs, restore archived objects, and export CSV.
- View and modify HTTP metadata, custom metadata, tags, ACLs, and Storage Class.
- Manage Object Lock and Legal Hold, and download or restore previous versions.

### Advanced Configuration

The bucket configuration editor supports reading, creating, updating, and deleting configurations where applicable:

- ACL, Bucket Policy, Policy Status, Public Access Block, and Object Ownership.
- CORS, Lifecycle, Versioning, Default Encryption, and Server Access Logging.
- Static Website, Requester Pays, Transfer Acceleration, and Object Lock.
- Bucket Tags, Event Notifications, and Replication.
- Intelligent-Tiering, Inventory, Metrics, and Storage Analytics.

Also includes multipart copy for large files, transfer progress and cancellation, directory synchronization, and listing and aborting incomplete multipart uploads.

## Download and Install

Prebuilt packages are published on the [Releases](../../releases) page. They are self-contained, so the .NET runtime is not required.

| Platform | Package | Install |
| --- | --- | --- |
| Windows (x64 / arm64) | `S3Viewer-<version>-win-*.exe` | Run the executable directly; no installer needed. |
| macOS (Apple Silicon / Intel) | `S3Viewer-<version>-macos-arm64.dmg` / `-x64.dmg` | Open the dmg and drag **S3 Viewer** into Applications. |
| Linux (amd64 / arm64) | `s3viewer_<version>_amd64.deb` / `_arm64.deb` | `sudo apt install ./s3viewer_<version>_amd64.deb` |

Notes:

- The packages are not code-signed. On Windows, SmartScreen may warn; choose **More info → Run anyway**. On macOS, right-click the app and choose **Open** the first time, or run `xattr -cr "/Applications/S3 Viewer.app"`.
- On Linux, install `libsecret-tools` and make sure a Secret Service (such as GNOME Keyring or KWallet) is running, otherwise credentials cannot be saved.

Releases are built by GitHub Actions (`.github/workflows/release.yml`) when a tag such as `v1.0.0` is pushed. The workflow can also be started manually from the Actions tab to produce artifacts without publishing a release.

## Requirements

- Windows 10/11, macOS, or Linux.
- [.NET 10 SDK](https://dotnet.microsoft.com/download).
- Linux requires `secret-tool` (usually provided by the `libsecret-tools` package) and a running Secret Service.
- An accessible S3 or S3-compatible service account.

Both the application and test projects target `net10.0`. Credentials are protected using platform secure storage.

## Build and Run

```powershell
dotnet restore S3Viewer.sln
dotnet build S3Viewer.sln
dotnet run --project src/S3Viewer
```

You can also run the build output directly:

```text
src/S3Viewer/bin/Debug/net10.0/
```

## Testing

```powershell
dotnet test tests/S3Viewer.Tests/S3Viewer.Tests.csproj
```

Test coverage includes:

- S3 keys, empty prefixes, and safe local download paths.
- Platform secure-storage boundaries and credential encryption/decryption round trips.
- Object pagination, versioning configuration, and AWS constant JSON conversion.
- Conditional metadata updates and ACL preservation.
- Avalonia XAML loading and bounds alignment for toolbar and form controls.

The project also uses Avalonia Headless + Skia for real layout rendering tests. Online S3 reads and writes require a valid service account and are not included in the offline unit tests.

## Usage

1. Select **Add connection**.
2. Enter a connection name, Region (optional), Access Key, and Secret Access Key.
3. For a compatible service, enter the full Endpoint, such as `https://s3.example.com`, and select Path-style if required by the service.
4. Select **Test connection**, then save and connect after the test succeeds.
5. Double-click a bucket to open its object list. Double-click a folder to enter it, or double-click a file to open its properties.

### Advanced JSON Configuration

On the bucket page, select **Bucket configuration**:

1. Select a configuration type on the left.
2. Select **Load** to read the current configuration and generate a write request.
3. Edit the JSON in **Write request**.
4. Select **Save configuration**. A delete button is also shown for configurations that support deletion.

JSON uses property names from the AWSSDK.S3 request models. Saving forcibly binds the request to the current bucket. Intelligent-Tiering, Inventory, Metrics, and Analytics also require a Configuration ID.

Example for enabling versioning:

```json
{
  "BucketName": "Replaced with the current bucket on save",
  "VersioningConfig": {
    "Status": "Enabled",
    "EnableMfaDelete": false
  }
}
```

> Deleting objects or bucket configurations, deleting missing items during synchronization, and modifying Object Lock can have irreversible effects. Verify the bucket and prefix before proceeding.

## Local Data

Connection settings are stored by default in `S3Viewer/connections.json` under the OS local application-data directory:

- Windows: `%LOCALAPPDATA%\S3Viewer\connections.json`
- macOS: `~/Library/Application Support/S3Viewer/connections.json`
- Linux: `$XDG_DATA_HOME/S3Viewer/connections.json` or `~/.local/share/S3Viewer/connections.json`

On Windows, Secret Access Key and Session Token values in the file are DPAPI ciphertext. On macOS and Linux, the file stores only Keychain or Secret Service entry references; the secrets themselves remain in the system key store. Files opened temporarily are written to the `S3Viewer` subdirectory under the system temporary directory.

## Project Structure

```text
src/S3Viewer/
  Models/        Connection, object, transfer, and advanced configuration models
  Services/      S3 APIs, transfers, synchronization, credentials, and path handling
  ViewModels/    Browser, configuration, and object property state
  Views/         Main window and management dialogs
  Styles/        Shared visual and layout conventions
tests/S3Viewer.Tests/
```

Main dependencies: Avalonia 11.3, AWSSDK.S3 3.7, CommunityToolkit.Mvvm, and Newtonsoft.Json.

## Current Limitations

- Does not include the original program's CloudFront, IAM, or Windows drive mounting features.
- Not compatible with the original program's proprietary client-side compression/encryption file format.
- Online behavior depends on the provider's S3 API implementation, account permissions, and regional support.

## License

This project is licensed under the [MIT License](LICENSE).
