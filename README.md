# fuse-preview

Preview and hot reload for Fuse apps on Android and iOS: devices, emulators and
the iOS simulator. It is the preview from fuse X Studio, taken out of Studio so it
runs without Xamarin.Mac and natively on Apple Silicon.

```
cd my-app
npm install --save-dev @fuse-open/uno @fuse-open/fuselibs @fuse-open/fuse-preview
npx fuse-preview ios-sim
```

fuse-preview builds a preview version of the app, installs and starts it, and
then keeps running. Saving a `.ux` file updates the running app; saving an image, font or other bundle file sends the new file over.

Changes to `.uno` code and to the `.unoproj` packages are not hot reloaded: stop
fuse-preview (Ctrl+C) and start it again to rebuild.

## Usage

```
fuse-preview <target> [project] [options]
```

| Target        | Runs the preview on                                                     |
|---------------|-------------------------------------------------------------------------|
| `android`     | the connected Android device, or the only emulator running              |
| `android-emu` | an Android emulator, starting the first AVD if none is running          |
| `ios`         | an iOS device over USB (needs `--device <udid>`)                         |
| `ios-sim`     | the booted iOS simulator, or boots the first iPhone simulator            |

`project` is a `.unoproj` or the directory that holds one. Without it,
fuse-preview uses the `.unoproj` in the current directory or the closest parent
directory, so it can be started from anywhere inside the project.

| Option                   | Meaning                                                           |
|--------------------------|-------------------------------------------------------------------|
| `--device <serial\|name>` | install on this device or simulator (adb serial, UDID or name)    |
| `--avd <name>`           | the emulator `android-emu` starts                                 |
| `--port <n>`             | the port the app connects to; the host uses the next one (default 12124) |
| `--no-launch`            | build and host, but do not install the app                        |
| `-v`, `--verbose`        | show tool commands, protocol messages and stack traces            |

## Install with npm

fuse-preview is an npm package, like uno and fuselibs. In the app's directory:

```
npm install --save-dev @fuse-open/uno @fuse-open/fuselibs @fuse-open/fuse-preview
npx fuse-preview android
```

Or install it globally (`npm install -g @fuse-open/fuse-preview`) and run
`fuse-preview` anywhere; uno and fuselibs still come from the app's
`node_modules`. It needs the .NET 6 runtime, and offers to install it on first
run if it is missing.

uno finds `@fuse-open/uno` and `@fuse-open/fuselibs` by itself in the app's
`node_modules`, so the app needs no `.unoconfig`. They are optional peer
dependencies: an app that points its `.unoconfig` at checkouts instead (see
below) does not get npm copies that would clash with them.

The package carries its own build of the uno compiler (the one fuse-preview was
built against), and uses `@fuse-open/uno` only for the standard library, so
keep the two at the same uno version.

## Setup from source

fuse-preview can also build against source checkouts of uno and fuselibs, next to it:

```
Fuse/
  uno/
  fuselibs/
  fuse-preview/
```

1. **Tools.** .NET 6 SDK. Xcode for iOS. The Android SDK and a JDK for Android
   (Android Studio's bundled JDK works).
2. **uno.** Build it (`make` in `uno/`, see its README). fuse-preview compiles
   against `uno/bin`.
3. **fuselibs.** Build the libraries once (`npm install && npm run build` in
   `fuselibs/`). After that, fuse-preview rebuilds the ones that change.
4. **Uno runtime assemblies.** `external/uno/` (git-ignored) holds the Uno CIL
   assemblies (`UnoCore.dll`, `Uno.Collections.dll`, ...). Copy them from the
   `MonoBundle` folder of any app built with `uno build -t=dotnet`.
5. **fuse-preview.**
   ```
   dotnet build src/FusePreview.Cli
   ```
   The executable is `src/FusePreview.Cli/bin/Debug/net6.0/fuse-preview`; put
   that directory on your `PATH`. If uno is not at `../uno`, pass its location:
   `dotnet build src/FusePreview.Cli -p:UnoRoot=/path/to/uno`.
6. **iOS simulator on Apple Silicon.** fuselibs links prebuilt HarfBuzz and ICU,
   which ship without an arm64 simulator build. Build them once with
   `fuselibs/scripts/build-ios-simulator.sh`.

### The app's `.unoconfig`

Each app needs a `.unoconfig` next to its `.unoproj` that points at the
checkouts. `testapp/unoconfig.example` is a template:

```
Packages.SourcePaths += /path/to/fuselibs/Source
Packages.SourcePaths += /path/to/fuse-preview/packages
Packages.SourcePaths += /path/to/uno/lib
uno.command: /path/to/uno/bin/uno

// Only needed when they are not found by themselves (see below).
android.sdk.directory: /path/to/android/sdk
java.jdk.directory: "/Applications/Android Studio.app/Contents/jbr/Contents/Home"
```

fuse-preview finds the toolchains in this order:

- **Android SDK:** `android.sdk.directory`, `$ANDROID_SDK`, `$ANDROID_HOME`, `~/Library/Android/sdk`.
- **JDK:** `java.jdk.directory`, `$JAVA_HOME`, Android Studio's bundled JDK.
- **Xcode:** `$DEVELOPER_DIR`, `xcode-select -p` if it points at an Xcode,
  then `/Applications/Xcode*.app`. Pointing `xcode-select` at the Command Line
  Tools is fine; fuse-preview does not use them.

## Troubleshooting

**Every library rebuilds on each run** ("Found 90 projects, 90 are out of
date"). fuse-preview copies uno's assemblies into its own `bin` when it is
built, so after changing or updating uno, rebuild fuse-preview too.

**`Killed: 9` when starting fuse-preview.** macOS caches code signatures per
file, and rebuilding can rewrite the executable in place. The build now replaces
the file instead; if it still happens, rebuild, or run
`cp fuse-preview fuse-preview.tmp && mv fuse-preview.tmp fuse-preview` in the
output directory.

**"has x86_64 code, but this Mac's simulators run arm64".** A prebuilt library
has no arm64 simulator build; see setup step 6.

**The port is in use.** Another fuse-preview is running. Stop it, or pass a
different `--port`.

**The app starts but stays blank, or shows an error.** Run with `-v`: it prints
every message between the host and the app and the full stack trace of UX
compile errors. Exceptions and log output from the app are always printed,
prefixed with `App:`.

**Android: the app cannot connect.** fuse-preview runs `adb reverse` for the
port and the one above it, so the device reaches this machine over USB. If the
app was started by hand, start it through fuse-preview again.

## How it works

```
fuse-preview ──► proxy (port)       ◄── preview app asks where the host is
             └─► host  (port + 1)   ◄── preview app connects, gets bytecode
```

1. The host builds a preview version of the app with uno, in-process. It adds
   `Fuse.Preview.Core` (the preview client) and replaces the app class, so the
   app starts as an empty shell that connects back to the host.
2. The launcher installs and starts it (`adb`, `simctl` or `devicectl`).
3. The host compiles the project's UX into bytecode and sends it. The app
   runs the bytecode in a small virtual machine instead of compiled code, which
   is what makes reloading fast.
4. On a change, the host compiles again and sends the new bytecode, or sends
   the changed bundle files.

### Layout

```
src/FusePreview.Cli/          the fuse-preview command
src/FusePreview.Host/         host: proxy, build, file watching, asset sync
src/FusePreview.Host/Launch/  installing and starting the app (Android, iOS)
src/FusePreview.Simulator/    UX compiler: parser, UXIL, code generation, bytecode
src/FusePreview.Protocol/     message types shared with the build
src/FusePreview.Core/         common code ported from Studio (paths, optionals, ...)
packages/Fuse.Preview.Core/   the preview client in the app (Uno)
packages/Outracks.Simulator/  the bytecode, messages and virtual machine (Uno)
testapp/                      a minimal app for trying changes
bin/fuse-preview.js           the npm launcher
scripts/                      npm packaging (pack.sh, the packed .unoconfig)
```

### Code shared between host and app

The bytecode and the messages are written by the host and read by the app, so
both compile the same files: the host project includes `Bytecode/`,
`Messages/`, `ObjectIdentifier.cs`, most of `Runtime/` and most of `Common/` from
`packages/Outracks.Simulator`. There is one copy; edit it there.

Three files are the exception and exist twice, a device version in
`packages/Outracks.Simulator/Common` and a host version in `src/FusePreview.Core`:
`BinaryMessage.cs` and `Tasks.cs` (the device versions use Uno streams and
threading) and `Optionals/Optional.cs` (C# needs a non-generic
`GetEnumerator`, Uno has no type for it, and Uno does not allow `partial` on a
struct). Change both versions together; `BinaryMessage` is the wire framing.

These files must be valid C# and valid Uno:

- No `#if`: Uno ignores it and compiles both branches.
- No Uno-only syntax such as `debug_log` or `extern(...)`. Call
  `Uno.Diagnostics.Log.Debug(...)` instead of `debug_log`.
- Import Uno namespaces (`Uno.Collections`, `Uno.IO`, ...) as usual. The host
  project adds `System`, `System.Collections.Generic`, `System.IO` and
  `System.Text` as global usings, so unqualified names (`List`, `Stream`,
  `StringBuilder`) resolve on both sides. Do not qualify them with `Uno.`.

Building fuse-preview checks the C# side; previewing any app checks the Uno side.

## Packaging

`npm pack` (and `npm publish`) runs `scripts/pack.sh` first, which builds what
the package ships:

- `bin/`: fuse-preview in Release, started by `bin/fuse-preview.js` through
  `dotnet-run`, and `bin/.unoconfig` (from `scripts/unoconfig`), which points uno at
  `packages/`.
- `packages/build/`: Release builds of the preview packages, which carry their
  sources, so the package does not need the `packages/` sources.

It uses the `uno` on `PATH`, or `../uno/bin/uno` (set `UNO` to choose another),
and needs uno and fuselibs built, as for running from source. The files that
are packed are listed under `files` in `package.json`; `.npmignore` replaces
`.gitignore` for npm, so the local `.unoconfig` is never packed.

## Debugging

- `-v` turns on debug output. Without the CLI, `FUSE_PREVIEW_DEBUG=1` does the
  same, and `FUSE_PREVIEW_TRACE=1` adds only the stack traces.
- `--no-launch` builds and hosts without installing, so you can start the
  installed app by hand or attach a debugger first. On Android, also run
  `adb reverse tcp:12124 tcp:12124` and `adb reverse tcp:12125 tcp:12125`
  (or your `--port` and the one above it); fuse-preview only does that when it
  launches the app.
- The generated preview project is in `<app>/build/preview/previewhost`.
