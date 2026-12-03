# Repository Guidelines

## Project Overview

S3 Viewer is a cross-platform desktop client for AWS S3 and S3-compatible services, built with C#, Avalonia, and AWSSDK.S3. It manages connections, buckets, objects, transfers, synchronization, object metadata/versions/locks, and advanced bucket configuration. Secrets use DPAPI on Windows, Keychain on macOS, and Secret Service on Linux.

The application targets `net10.0` and supports Windows, macOS, and Linux desktops; it is not a web project.

## Architecture & Data Flow

- `Program` starts Avalonia. `App.OnFrameworkInitializationCompleted` creates `ProfileStore` and `S3ClientFactory`, then injects them into `MainViewModel` as `MainWindow.DataContext`.
- XAML views bind to observable view models. View code-behind handles Avalonia events, file pickers, drag/drop, and dialogs; S3 operations belong in view models/services, not XAML handlers.
- `MainViewModel` owns connection, navigation, filtering, selection, and transfer state. It creates one `S3Service` per selected profile and disposes the previous service when reconnecting.
- `S3Service` wraps `IAmazonS3`, maps AWS responses into models, and implements object operations. `S3Service.Advanced.cs` is the other half of the same partial class and dispatches JSON-based bucket configuration through `OperationList` and `Handlers`.
- `ProfileStore` asynchronously loads/saves `connections.json` under the operating system's local application-data directory. Plaintext secrets remain `[JsonIgnore]`; `SecretProtector` uses DPAPI on Windows and native keychain references on macOS/Linux. Writes are serialized with `SemaphoreSlim` and use a temporary-file replacement.
- Transfers run as background tasks with per-item `CancellationTokenSource` and `IProgress<TransferProgress>`. UI refreshes are marshaled through `Dispatcher.UIThread`.

## Key Directories

| Path | Purpose |
| --- | --- |
| `src/S3Viewer/Models/` | Connection, browser, transfer, synchronization, and advanced-operation models |
| `src/S3Viewer/Services/` | S3 API wrapper, client construction, credential persistence, error formatting, and path safety |
| `src/S3Viewer/ViewModels/` | MVVM state and application operations |
| `src/S3Viewer/Views/` | Avalonia windows/dialogs and interaction code-behind |
| `src/S3Viewer/Styles/Controls.axaml` | Shared brushes, icons, control themes, and layout styling |
| `tests/S3Viewer.Tests/` | Offline unit tests and headless Avalonia rendering/layout tests |

## Development Commands

Run from the repository root with the .NET 10 SDK:

```powershell
dotnet restore S3Viewer.sln
dotnet build S3Viewer.sln
dotnet build S3Viewer.sln -c Release
dotnet run --project src/S3Viewer
dotnet test tests/S3Viewer.Tests/S3Viewer.Tests.csproj
```

Run a focused test class while iterating:

```powershell
dotnet test tests/S3Viewer.Tests/S3Viewer.Tests.csproj --filter "FullyQualifiedName~S3ServiceTests"
```

There is no repository-specific lint, formatter, coverage, or CI command. Do not invent package-manager or Node/Bun workflows; dependencies are NuGet `PackageReference` entries in the two `.csproj` files.

## Code Conventions & Common Patterns

- Use file-scoped namespaces, nullable reference types, implicit usings, `sealed` concrete types, records for immutable values, and modern C# collection expressions (`[]`). Match existing naming: PascalCase public members, `_camelCase` fields, and `Async` suffixes for asynchronous methods.
- MVVM uses CommunityToolkit source generators: view models are `partial`, derive from `ObservableObject`, and declare `[ObservableProperty] private Type _name;`. Use `ObservableCollection<T>` for bound collections. Raise dependent-property notifications explicitly with `OnPropertyChanged`, as `MainViewModel` does for navigation and filters.
- Constructor injection is manual. `MainViewModel` depends on `IS3ClientFactory`; `S3Service` also accepts `IAmazonS3` directly for Moq-based tests. Preserve these seams rather than constructing AWS clients inside operations.
- Dialogs intentionally receive service context through constructors; the project suppresses `AVLN3001` for this pattern. Compiled bindings are enabled globally: set `x:DataType` on views/templates, and retain targeted `x:CompileBindings="False"` where `DataGridTextColumn` requires it.
- View-model operation wrappers (`RunBusyAsync`/`RunAsync`) guard reentry with `IsBusy`, clear `Error`, format failures through `S3Error.Describe`, and restore busy state in `finally`. Pass `CancellationToken` through service calls, normally as the final optional parameter.
- Keep S3 key/prefix handling centralized in `S3Path`. Prefixes use `/`, have no leading slash, and non-empty normalized prefixes end in `/`; reject `.`/`..` segments and preserve ordinal S3 key comparisons. Use `SafeLocalPath` for every key-derived local path.
- Preserve operation safeguards: deletion expands prefixes and chunks version deletes at 1,000 keys; copies over 5 GiB use multipart copy and abort on failure; metadata updates use ETag preconditions and restore ACLs after self-copy.
- Advanced configuration JSON uses AWSSDK request-property names and Newtonsoft.Json converters. `SetIdentity` deliberately overwrites user-supplied bucket/configuration IDs with the current selection. Add or change an advanced operation in both `OperationList` and `Handlers`, including read/write/delete capability flags.
- Destructive behavior is part of the public workflow: recursive delete/move, synchronization with `DeleteMissing`, and Object Lock changes require careful call-site confirmation and regression coverage.

## Important Files

| File | Why it matters |
| --- | --- |
| `src/S3Viewer/Program.cs` | Process entry point and Avalonia builder |
| `src/S3Viewer/App.axaml.cs` | Composition root and initial window/view-model creation |
| `src/S3Viewer/ViewModels/MainViewModel.cs` | Main navigation, connection, filtering, and transfer state machine |
| `src/S3Viewer/Services/S3Service.cs` | Core S3 behavior, transfers, synchronization, and safety invariants |
| `src/S3Viewer/Services/S3Service.Advanced.cs` | Advanced bucket-operation registry, JSON conversion, and request identity binding |
| `src/S3Viewer/Services/ProfileStore.cs` | Cross-platform credential persistence and serialized file writes |
| `src/S3Viewer/Services/S3Path.cs` | Prefix normalization, key rewriting, and local traversal protection |
| `src/S3Viewer/Views/MainWindow.axaml` | Primary layout, bindings, and named controls used by UI tests |
| `src/S3Viewer/S3Viewer.csproj` | Target framework, package versions, compiled-binding default, and warning policy |

## Runtime/Tooling Preferences

- Required: Windows 10/11, macOS, or Linux and the .NET 10 SDK. Both projects target `net10.0`; macOS uses the built-in `security` tool and Linux requires `secret-tool` with an available Secret Service.
- Use `dotnet` CLI or a Visual Studio version supporting .NET 10; `S3Viewer.sln` contains both application and test projects.
- Major libraries: Avalonia 11.3, AWSSDK.S3 3.7, CommunityToolkit.Mvvm 8.4, Newtonsoft.Json, and System.Security.Cryptography.ProtectedData. Update versions in `src/S3Viewer/S3Viewer.csproj`, not generated `obj/project.assets.json`.
- Online S3 behavior requires user-supplied credentials and a compatible endpoint. Never commit credentials or plaintext `connections.json`; local files under `bin/`, `obj/`, `.vs/`, and test artifacts are ignored.

## Testing & QA

- Frameworks: xUnit, Moq, Avalonia.Headless.XUnit, and Skia. Service tests mock `IAmazonS3`; they must remain offline and require no S3 account.
- Use `[Fact]`/`[Theory]` for services and `[AvaloniaFact]` for real XAML/layout tests. UI tests use `TestAppBuilder`, show actual controls, and drain work with `Dispatcher.UIThread.RunJobs()`.
- Existing names describe behavior and expectation, for example `SafeLocalPathRejectsTraversal` and `MetadataUpdateUsesQuotedEtagAndRestoresAcl`. Follow that style and use unique temporary paths for filesystem tests.
- `S3PathTests`, `ProfileStoreTests`, and `S3ServiceTests` cover path safety, secret encryption, object listing, recursive deletion, conditional metadata updates, and advanced JSON binding. `MainWindowTests` and `LayoutAlignmentTests` guard named controls and actual alignment.
- The optional `S3VIEWER_SCREENSHOT` environment variable enables rendered-frame output in `MainWindowRendersPopulatedReferenceLayout`; without it that test returns early.
- No coverage threshold is configured. For behavior changes, run the relevant focused tests first, then the full test project before finishing; add coverage for changed safety, cancellation, pagination, credential, or layout behavior.
