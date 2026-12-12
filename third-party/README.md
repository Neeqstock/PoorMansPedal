# Third-party notices and release status

The project's own original work is GPL-3.0-only. Third-party material remains under
its own license. These notices describe the v0.1.0 desktop and Android prerelease
builds, not an audit of a separate daemon binary distribution.

The desktop no longer uses InputSimulatorPlus; keyboard injection on Windows uses
the project's own SendInput backend. The older prerelease packages containing
`WindowsInput.dll` are superseded and must not be distributed as GPL-compatible.
This inventory is not legal advice; consult qualified counsel where appropriate.

## Desktop: Linux x64 and Windows x64

| Component | Distributed files / scope | License and attribution |
|---|---|---|
| .NET runtime 9.0.23 and System.IO.Pipelines 8.0.0 | Self-contained runtime and `System.IO.Pipelines.dll` | [MIT license](desktop/DOTNET-LICENSE.txt); runtime notices: [Linux](desktop/DOTNET-LINUX-NOTICES.txt), [Windows](desktop/DOTNET-WINDOWS-NOTICES.txt). Source: [dotnet/runtime](https://github.com/dotnet/runtime). |
| Avalonia 11.3.23 | `Avalonia*.dll` | [MIT license](desktop/AVALONIA-LICENSE.txt); copyright AvaloniaUI OÜ. [Source](https://github.com/AvaloniaUI/Avalonia/tree/03bd7e694d8ae1247663b8a9a36f536f785c2bd3). |
| ANGLE 2.1.25547.20250602 | `av_libglesv2.dll`, Windows only | [BSD-style license](desktop/ANGLE-LICENSE.txt), Copyright 2018 The ANGLE Project Authors. Supplied by `Avalonia.Angle.Windows.Natives`. |
| SkiaSharp 2.88.9 and HarfBuzzSharp 8.3.1.1 | Managed `SkiaSharp.dll`, `HarfBuzzSharp.dll` and platform-native libraries | [MIT license](desktop/SKIASHARP-HARFBUZZSHARP-LICENSE.txt), copyright Xamarin and Microsoft; [native third-party notices](desktop/SKIASHARP-HARFBUZZSHARP-NOTICES.txt). Source: [SkiaSharp](https://github.com/mono/SkiaSharp/tree/v2.88.9), [HarfBuzzSharp](https://github.com/mono/SkiaSharp). |
| MicroCom.Runtime 0.11.0 | `MicroCom.Runtime.dll` | [MIT license](desktop/MICROCOM-LICENSE.txt), Copyright 2021 Nikita Tsukanov. [Source](https://github.com/kekekeks/MicroCom). |
| Tmds.DBus.Protocol 0.21.3 | `Tmds.DBus.Protocol.dll` | [MIT license](desktop/TMDS-DBUS-LICENSE.txt), Alp Toker, other contributors and Tom Deseyn. [Source](https://github.com/tmds/Tmds.DBus/tree/8cb04f66c330b64244e996ff68f685f27f7381a0). |
| Caveat | Embedded `caveat.ttf` font | [SIL OFL 1.1](desktop/CAVEAT-LICENSE.txt), Copyright 2014 The Caveat Project Authors. [Source](https://github.com/googlefonts/caveat). |
| Wood 049 | Adapted `wood-light.png` texture, also in Android | [CC0 1.0](CC0-1.0.txt); created using [Wood 049](https://ambientcg.com/a/Wood049) from ambientCG. Resized and center-cropped from its color map. [License details](https://docs.ambientcg.com/license/). |

`Avalonia.BuildServices` is a build dependency, not a desktop runtime component.
The dependency graph lists other-platform native packages as well; only the native
libraries for the archive's target platform are included.

## Android

The APK includes Kotlin standard library 2.0.21 and the CC0 wood texture. Its
runtime dependency graph also includes JetBrains Annotations 13.0. See the
[Android notices](android/NOTICES.txt), [Apache 2.0](android/APACHE-2.0.txt),
Kotlin's GWT, Guava and Boost notices listed there, and [CC0](android/CC0-1.0.txt);
these files are packaged in the APK's `assets/`.
Android platform libraries and the Gradle toolchain are not bundled app dependencies.

## Bundled source assets

The daemon source includes Pico CSS 2.1.1 ([MIT notice](PICO-LICENSE.md))
and Caveat ([OFL notice](desktop/CAVEAT-LICENSE.txt)).
Their existing notices must be retained. The Gradle wrapper is distributed with the
source and its scripts state Apache 2.0; see [Apache 2.0](android/APACHE-2.0.txt).
The origin of the daemon's `wood-light.svg` has not been established. A daemon
distribution and its other dependencies are outside this inventory and need a
separate review.

## Maintaining this inventory

For each new release, inspect each target's published files and `.deps.json`, NuGet
package metadata and native notices. Run `./gradlew :app:dependencies --configuration
debugRuntimeClasspath` for the debug APK (or the matching release configuration)
and inspect the APK contents. Recheck embedded assets, upstream version-specific
licenses, bundled runtimes, and source correspondence; include applicable texts and
notices in every distribution. Update this inventory when versions or assets change.
