# Third-party components

The application includes these components. Exact versions are in `src/KinSQL.Desktop/packages.lock.json`.

| Component | Use | License |
|---|---|---|
| [.NET](https://github.com/dotnet/runtime) and its extensions | Runtime and libraries | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia), MicroCom | Interface | MIT |
| [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) | Editor | MIT |
| [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet) | Models of the screens | MIT |
| [MySqlConnector](https://github.com/mysql-net/MySqlConnector) | MySQL and MariaDB | MIT |
| [Npgsql](https://github.com/npgsql/npgsql) | PostgreSQL | PostgreSQL License |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) | SQLite | MIT |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) | SQLite | Apache 2.0 |
| [SSH.NET](https://github.com/sshnet/SSH.NET) | SSH tunnels | MIT |
| [Bouncy Castle](https://github.com/bcgit/bc-csharp) | Included by SSH.NET | MIT |
| [SQLite](https://sqlite.org) | Included by SQLitePCLRaw | Public domain |
| [SkiaSharp and HarfBuzzSharp](https://github.com/mono/SkiaSharp) | Drawing of the interface and text | MIT |
| [Skia](https://skia.org) | Included by SkiaSharp | BSD 3-Clause |
| [HarfBuzz](https://github.com/harfbuzz/harfbuzz) | Included by HarfBuzzSharp | MIT (old style) |
| [ANGLE](https://chromium.googlesource.com/angle/angle) | Graphics in Windows | BSD 3-Clause |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) | Desktop in Linux | MIT |
| [Velopack](https://github.com/velopack/velopack) | Installer and updates | MIT |
| [Inter](https://github.com/rsms/inter) | Font of the interface | OFL 1.1 |
| [DM Mono](https://github.com/googlefonts/dm-mono) | Font of the editor | OFL 1.1, in `src/KinSQL.Desktop/Assets/Fonts/DMMono-OFL.txt` |
| [Manrope](https://github.com/sharanda/manrope) | Font of the name and the titles | OFL 1.1, in `src/KinSQL.Desktop/Assets/Fonts/Manrope-OFL.txt` |
| [Lucide](https://lucide.dev) | Icons | ISC, and MIT for the ones of Feather, in `src/KinSQL.Desktop/Assets/Icons/Lucide-LICENSE.txt` |

Only for tests: [xUnit.net](https://github.com/xunit/xunit), Apache 2.0.

The full texts are in [THIRD-PARTY-LICENSES.txt](THIRD-PARTY-LICENSES.txt), that `tools/licenses/build.sh` writes. The application
includes it and shows it.
