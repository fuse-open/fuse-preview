# fuse-preview

Live preview for Fuse apps. fuse-preview builds your app, installs it on an
Android or iOS device, emulator or simulator, and updates it as you edit: save a
`.ux` file and the running app changes.

It is the live preview from fuse X Studio, packaged as a command line tool: you
do not need Studio installed, and it runs natively on Apple Silicon.

```
cd my-app                    # the folder with your .unoproj
npm install --save-dev @fuse-open/uno @fuse-open/fuselibs @fuse-open/fuse-preview
npx fuse-preview ios-sim     # or: android, android-emu
```

See [Requirements](#requirements) for what each platform needs.

---

## Using fuse-preview

### Requirements

- Node.js and npm.
- The .NET 6 runtime. If it is missing, fuse-preview offers to install it the
  first time it runs.
- For Android: the Android SDK and a JDK (the one bundled with Android Studio
  works).
- For iOS: Xcode.

### Install

Install fuse-preview in your app together with uno and fuselibs, as in the
example above, and run it with `npx fuse-preview`. You can also install it
globally (`npm install -g @fuse-open/fuse-preview`) and run `fuse-preview`;
uno and fuselibs then still come from the app's `node_modules`.

No other setup is needed: uno finds uno and fuselibs in the app's
`node_modules`. (`.unoconfig` is uno's optional settings file; you only need one
to point at tools fuse-preview cannot find, see below.)

### Run

```
fuse-preview <target>... [project] [options]
```

| Target        | Previews on                                                         |
|---------------|---------------------------------------------------------------------|
| `android`     | the connected Android device, or the only running emulator          |
| `android-emu` | an Android emulator; starts the first AVD if none is running        |
| `ios`         | an iOS device connected by USB (needs `--device <udid>`, see [iOS devices](#ios-devices)) |
| `ios-sim`     | the booted iOS simulator; boots the first iPhone simulator if none is |

Give several targets to preview on all of them at once, for example
`fuse-preview android ios-sim`. Each app is built in turn and installed as soon
as its build is done, and every save updates all of them.

The preview app is installed as *Name (preview)*, where *Name* is the
project's `Title`, or the project name if it has none. Its icon is the app's
icon (the largest of `Icon` and the per-size `Android.Icons` and `iOS.Icons`)
with a play badge, or the Fuse preview icon if the app has none.

`project` is a `.unoproj` file or the folder that contains one. If you leave it
out, fuse-preview looks for a `.unoproj` in the current folder, then in each
parent folder, so you can run it from anywhere inside the app.

| Option                    | Effect                                                         |
|---------------------------|----------------------------------------------------------------|
| `--device <serial\|name>` | use this device or simulator (adb serial, UDID or name)        |
| `--device <target>=<id>`  | the same for one of several targets, e.g. `--device ios=<udid>`; repeat for others |
| `--avd <name>`            | the emulator `android-emu` starts                              |
| `--port <n>`              | use ports n and n+1, which must both be free (default 12124 and 12125) |
| `--no-launch`             | build and serve the preview, but do not install the app        |
| `--no-rebuild`            | do not rebuild and reinstall the app when its code changes; press `b` instead |
| `--tablet`                | preview on an iPad simulator, or a tablet emulator (see below) |
| `--lan`                   | let apps connect over the network (see below)                  |
| `--build-only`            | build every target, then exit (non-zero if a build failed)     |
| `-D<NAME>`                | build with this define, as with `uno build -D` (see below)     |
| `-v`, `--verbose`         | show tool commands, messages between host and app, and stack traces |
| `--version`               | show the fuse-preview version and the uno version it was built with |
| `-h`, `--help`            | show help                                                      |

Stop fuse-preview with Ctrl+C.

**Tablets.** With `--tablet`, `ios-sim` uses a booted iPad simulator, or boots
the first one, and `android-emu` uses a running tablet emulator, or starts one.
If no tablet AVD exists, fuse-preview creates *Fuse Preview Tablet* (a 10"
tablet screen, 1920x1200) from the system image of an AVD you have; it takes a few GB once
used. `--device` and `--avd` still pick a specific one, e.g.
`--device "iPad mini"`.

**Network.** fuse-preview only accepts connections from this machine:
simulators share its network, and Android devices and emulators reach it over
USB through `adb reverse`. The `ios` target needs the local network, so with it
fuse-preview also listens there; `--lan` does the same for other targets, e.g.
for an Android device on Wi-Fi. Either way, an app has to present a token that
fuse-preview builds into the preview app (kept in `build/preview/.token`), so
other programs on the network cannot fetch your project.

Like apps built with fuselibs 3, the preview renders with native iOS and Android
views. If your app is built with `-DENABLE_IMPLICIT_GRAPHICSVIEW` to render with
OpenGL instead, preview it the same way:
`fuse-preview ios-sim -DENABLE_IMPLICIT_GRAPHICSVIEW`.

### While it runs

Press a key in the terminal where fuse-preview runs:

| Key | Does                                                                 |
|-----|----------------------------------------------------------------------|
| `r` | restart every app from a clean state, without rebuilding             |
| `b` | rebuild the app and install it again, as when its code changes       |
| `m` | open the developer menu in every app                                 |
| `h` | show these keys                                                      |

The **developer menu** in the app can also be opened by holding three fingers on
the screen for a second. It shows which app and device you are on, and has:

- **Restart app**: run the current UX again from a clean state, for example to
  test what the app does at startup.
- **Back button**: send the app a hardware back button press, to test back
  navigation on iPhones, which have no back button.

### When something goes wrong

Errors show in the app, over what you are previewing, and in the terminal:

- **UX that does not compile**: the file, line and message, e.g.
  `MainView.ux:3: error: 'Text' does not have a property called 'Colr'`. The
  app keeps running the last UX that compiled; the error goes away when you save
  a fix.
- **An exception, or a JavaScript error, that stops the app**: the message and
  where it happened (the JavaScript file and line for JavaScript errors). Save a
  file to reload, or tap **Restart app**. The whole stack trace is in the
  terminal.
- **Errors the app reports while running**, such as a binding that cannot be
  resolved. Warnings only go to the terminal.

**Dismiss** hides the error until a new one comes. Run with `-v` to also see
the protocol messages between fuse-preview and the app.

### iOS devices

List connected devices and their UDIDs with `xcrun devicectl list devices`.
Installing on a device needs code signing: fuse-preview uses the development
team set as `iOS.DevelopmentTeam` in the `.unoproj` or `ios.developmentTeam` in
`.unoconfig`, or else the first one it finds among your signing certificates.

### What updates live

| You change                                       | What happens                          |
|--------------------------------------------------|---------------------------------------|
| `.ux` files                                      | the app updates in place              |
| JavaScript, images, fonts and other bundle files | the new file is sent to the app       |
| `.uno` code, native code (`.java`, `.kt`, `.m`, `.mm`, `.h`, `.c`, `.cpp`, `.swift`), or the `.unoproj` | the app is rebuilt and installed again, which restarts it |

Code is compiled into the app, so it cannot be swapped into a running one the way
UX is. When you save a code file, fuse-preview rebuilds the app in the
background, into the same folder, so only what changed is built again (around
15-30 seconds for a small change on the iOS simulator). Meanwhile the app keeps
running and shows a blue *Rebuilding the app* card. UX you save during the build
is loaded once the new app starts, so UX that uses a class you just added does not
fail with "type not found". If the code does not build, the app keeps running the
previous build, shows the errors in a red card, and the next save tries again.
With `--no-rebuild`, nothing happens until you press `b`.

### Finding Android and iOS tools

fuse-preview looks for each tool in this order:

- **Android SDK:** `android.sdk.directory` in `.unoconfig`, `$ANDROID_SDK`,
  `$ANDROID_HOME`, then `~/Library/Android/sdk`.
- **JDK:** `java.jdk.directory` in `.unoconfig`, `$JAVA_HOME`, then Android
  Studio's bundled JDK.
- **Xcode:** `$DEVELOPER_DIR`, then `xcode-select -p` if it points at an Xcode,
  then `/Applications/Xcode*.app`. It does not matter if `xcode-select` points
  at the Command Line Tools.

You only need to set these when they are not found. Put them in the app's
`.unoconfig` or in `~/.unoconfig`:

```
android.sdk.directory: /path/to/android/sdk
java.jdk.directory: "/Applications/Android Studio.app/Contents/jbr/Contents/Home"
```

### Troubleshooting

**The app starts but stays blank, or shows an error.** Run again with `-v` to
see every message between fuse-preview and the app, and the full stack trace of
UX errors. Errors and log output from the app are always printed, starting with
`App:`.

**"Port 12124 or 12125 is already in use".** Another fuse-preview, or another
program, is using one of the two ports. Stop it, or use `--port` with a
different number.

**"fuse-preview was built with uno X, but this app uses uno Y".** fuse-preview
brings its own uno compiler, and the app's `@fuse-open/uno` provides the
standard library. If the preview fails to build, install the uno version
fuse-preview names.

**"fuse-preview refused this app".** The app was built by a different version
of fuse-preview, or for a different token, e.g. after `build/` was deleted. Run
fuse-preview again so it rebuilds and reinstalls the app.

**Android: the app cannot connect.** fuse-preview runs `adb reverse` so that the
app reaches your computer over USB. That only happens when fuse-preview installs
the app, so if you started the app yourself, run fuse-preview again.

**iOS simulator: "has x86_64 code, but this Mac's simulators run arm64".** One
of the prebuilt libraries the app links (such as HarfBuzz or ICU) has no Apple
Silicon simulator build. With fuselibs from npm, use a fuselibs release that
includes them, or preview on a device with `ios`. With a fuselibs checkout, run
`scripts/build-ios-simulator.sh` in `fuselibs/` once.

---

## Working on fuse-preview

### Building from source

fuse-preview builds against source checkouts of uno and fuselibs, placed next
to it:

```
Fuse/
  uno/
  fuselibs/
  fuse-preview/
```

1. **Tools.** The .NET 6 SDK, plus Xcode and the Android SDK as above.
2. **uno.** Build it: run `make` in `uno/` (see uno's README).
3. **fuselibs.** Build the libraries once: `npm install && npm run build` in
   `fuselibs/`. After that, fuse-preview rebuilds only the libraries that
   change.
4. **Uno runtime assemblies.** Run `scripts/update-uno-runtime.sh`. It fills
   `external/uno/` with the Uno standard libraries compiled for .NET
   (`UnoCore.dll`, `Uno.Collections.dll`, ...), which fuse-preview compiles
   against. uno's own build does not produce them. Run the script again after
   you update uno; `external/uno/SOURCE.txt` records which uno they came from.
5. **fuse-preview.** Build it:
   ```
   dotnet build src/FusePreview.Cli
   ```
   The program is `src/FusePreview.Cli/bin/Debug/net6.0/fuse-preview`; add that
   folder to your `PATH`. If uno is not at `../uno`, give its location with
   `-p:UnoRoot=/path/to/uno`.
6. **iOS simulator on Apple Silicon.** fuselibs links prebuilt HarfBuzz and ICU
   libraries that have no Apple Silicon simulator build. Build them once with
   `fuselibs/scripts/build-ios-simulator.sh`.

**After updating uno:** rebuild uno, run `scripts/update-uno-runtime.sh`, then
rebuild fuse-preview. fuse-preview keeps its own copy of uno's compiler, so
skipping the last step makes every library rebuild on each run.

Try your changes with the small app in `testapp/`: `fuse-preview ios-sim testapp`
(or `android`).

### Tests and CI

```
npm test                      # or: dotnet test fuse-preview.sln
```

The unit tests cover argument parsing, finding the project, the uno version
check and the wire format between host and app. To check that real preview
apps still build, use `--build-only`, for example
`fuse-preview android ios-sim testapp --build-only`.

`.github/workflows/ci.yml` builds uno, fuselibs and fuse-preview, runs the tests
and packs the npm package. Repository variables choose the uno and fuselibs
repositories and branches. The `smoke` job builds the test app for Android and
the iOS simulator; it is off until `SMOKE_BUILDS` is `true`, because it needs
native libraries that are not published yet.

### Configuration (`.unoconfig`)

fuse-preview's own `.unoconfig` points at `../uno` and `../fuselibs`. uno reads
it whenever fuse-preview runs from this checkout, so with the folder layout above,
apps need no `.unoconfig` of their own.

If your checkouts are somewhere else, give the app a `.unoconfig` next to its
`.unoproj` (`testapp/unoconfig.example` is a template):

```
searchPaths.sources += /path/to/uno/lib
searchPaths.sources += /path/to/fuselibs/Source
searchPaths.sources += /path/to/fuse-preview/packages
uno.command: /path/to/uno/bin/uno
```

### How it works

```
fuse-preview ──► proxy (port)       ◄── the app asks where the host is
             └─► host  (port + 1)   ◄── the app says hello, then receives bytecode
```

The app's first message to the host (`Hello`) carries the protocol version and
the token built into it. The host answers anything else with an error the app
shows, and closes the connection. Raise `Hello.CurrentProtocol` when a change to
the messages means apps and hosts of different versions no longer understand
each other.

1. **Build.** The host builds a preview version of the app with uno. It adds
   the preview client (`Fuse.Preview.Core`) and replaces the app's main class, so
   the app starts empty and connects back to the host.
2. **Install.** fuse-preview installs and starts the app (`adb`, `simctl` or
   `devicectl`).
3. **Run.** The host compiles the app's UX into bytecode and sends it. The app
   runs the bytecode in a small virtual machine instead of compiled code, which
   is why updates are fast.
4. **Update.** When a file changes, the host sends new bytecode, or the changed
   bundle file.

### Project layout

```
src/FusePreview.Cli/          the fuse-preview command
src/FusePreview.Host/         the host: proxy, build, file watching, asset sync
                                PreviewRunner     starts the proxy and host, terminal keys
                                SimulatorServer   accepts apps, broadcasts commands
                                TargetBuilds      builds each target, starts installs
                                AppSession        one connected app: hello, UX, assets
                                AppOutput         what the terminal shows
src/FusePreview.Host/Launch/  installing and starting the app (Android, iOS)
src/FusePreview.Simulator/    the UX compiler: parser, UXIL, code generation
src/FusePreview.Core/         common code from Studio (paths, optionals, ...)
packages/Fuse.Preview.Core/   the preview client inside the app (Uno)
packages/Outracks.Simulator/  bytecode, messages and the virtual machine (Uno)
src/FusePreview.Tests/        unit tests
bin/fuse-preview.js           the npm launcher
scripts/                      runtime and npm packaging scripts
testapp/                      a small app for trying changes
```

### Code shared between host and app

The host writes bytecode and messages, and the app reads them, so both compile
the same source files from `packages/Outracks.Simulator`: `Bytecode/`,
`Messages/`, `ObjectIdentifier.cs`, and most of `Runtime/` and `Common/`. There
is one copy of each; edit it there.

These files must compile as both C# and Uno:

- **No `#if`.** Uno ignores it and compiles both branches.
- **No Uno-only syntax**, such as `debug_log` or `extern(...)`. Use
  `Uno.Diagnostics.Log.Debug(...)` instead of `debug_log`.
- **Do not qualify common types with `Uno.`.** Import Uno namespaces
  (`Uno.Collections`, `Uno.IO`, ...) as usual and write `List`, `Stream` or
  `StringBuilder`. On the host, global usings for `System`,
  `System.Collections.Generic`, `System.IO` and `System.Text` make the same names
  resolve to .NET types.

Building fuse-preview checks the C# side; previewing any app checks the Uno side.

Three files cannot be shared, so each has a device copy in
`packages/Outracks.Simulator/Common` and a host copy in `src/FusePreview.Core`.
Change both copies together:

| File                     | Why it has two copies                                         |
|--------------------------|---------------------------------------------------------------|
| `BinaryMessage.cs`       | the device version uses Uno streams. This is the wire format. |
| `Tasks.cs`               | the device version uses Uno threading                         |
| `Optionals/Optional.cs`  | C# needs a method Uno has no type for, and Uno cannot split a struct with `partial` |

### Debugging

- `-v` turns on debug output. If you run the host directly (for example from an
  IDE, without `fuse-preview`), set `FUSE_PREVIEW_DEBUG=1` for the same output,
  or `FUSE_PREVIEW_TRACE=1` for stack traces only.
- `--no-launch` builds and serves the preview without installing the app, so you
  can start the app yourself or attach a debugger first. On Android, then also run
  `adb reverse tcp:12124 tcp:12124` and `adb reverse tcp:12125 tcp:12125` (your
  `--port` and the port after it).
- The generated preview project is in `<app>/build/preview/previewhost`.

### Troubleshooting

**Every library rebuilds on each run** ("Found 90 projects, 90 are out of
date"). fuse-preview is using an older copy of uno's compiler. Rebuild
fuse-preview after changing or updating uno.

**`Killed: 9` when starting fuse-preview.** macOS cached the old code signature
for the file. In the output folder, run
`cp fuse-preview fuse-preview.tmp && mv fuse-preview.tmp fuse-preview`.

### Packaging for npm

`npm pack` and `npm publish` first run `scripts/pack.sh`, which builds what the
package contains:

- `bin/`: fuse-preview built in Release, the launcher `bin/fuse-preview.js`
  (which starts it through `dotnet-run`), and `bin/.unoconfig` (copied from
  `scripts/unoconfig`), which tells uno where the preview packages are.
- `packages/build/`: Release builds of the preview packages. They include their
  sources, so the package does not need `packages/` itself.

The script uses `uno` from your `PATH`, or `../uno/bin/uno`; set `UNO` to use
another. uno and fuselibs must be built, as for building from source. Only the
files listed under `files` in `package.json` are packed, so the checkout's own
`.unoconfig` stays out.

About the published package:

- **It brings its own uno compiler**, the one fuse-preview was built against.
  It uses the app's `@fuse-open/uno` only for the standard library, so keep the
  two at the same uno version.
- **uno and fuselibs are optional peer dependencies.** npm does not install them
  automatically, so an app that uses checkouts through `.unoconfig` does not get
  npm copies that would conflict with them.

## License

MIT, see [LICENSE.txt](LICENSE.txt). fuse-preview is derived from the preview in
[fuse X Studio](https://github.com/fuse-open/fuse-studio). It uses
[ImageSharp](https://github.com/SixLabors/ImageSharp) 2.1 (Apache-2.0) to draw
the preview icon.
