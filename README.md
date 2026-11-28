# fuse-preview

Live preview for Fuse apps. fuse-preview builds your app, installs it on an
Android or iOS device, emulator or simulator, and updates it as you edit: save a
`.ux` file and the running app changes.

It is the live preview from fuse X Studio, packaged as a command line tool: you
do not need Studio installed. It runs on macOS (Android and iOS, natively on
Apple Silicon), and on Windows and Linux (Android).

```
cd my-app                        # the folder with your .unoproj
npm install --save-dev @fuse-open/uno @fuse-open/fuselibs @fuse-open/fuse-preview
npx fuse-preview android-emu     # or: android; on a Mac also ios-sim, ios
```

See [Requirements](#requirements) for what each platform needs.

---

## Using fuse-preview

### Requirements

|                    | macOS                                   | Windows 10/11 (x64)   | Linux (x64)           |
|--------------------|-----------------------------------------|-----------------------|-----------------------|
| Targets            | `android`, `android-emu`, `ios`, `ios-sim` | `android`, `android-emu` | `android`, `android-emu` |
| Node.js 18 or later, with npm | yes                          | yes                   | yes                   |
| .NET runtime 6 or later (8 recommended) | `brew install dotnet`, or the [installer](https://dotnet.microsoft.com/download) | `winget install Microsoft.DotNet.Runtime.8` | `sudo apt-get install -y dotnet-runtime-8.0` (Ubuntu 22.04 and later), `sudo dnf install dotnet-runtime-8.0` (Fedora), or [dotnet-install.sh](#installing-net-without-root) |
| Android            | Android Studio, see below               | the same              | the same              |
| Android emulator   | nothing more                            | Windows Hypervisor Platform, or the Android Emulator hypervisor driver from the SDK Manager | KVM: `/dev/kvm` must be usable, so add yourself to the `kvm` group (`sudo usermod -aG kvm $USER`, then log in again) |
| Android device over USB | nothing more                       | the phone maker's USB driver, if `adb devices` does not list the phone | udev rules for Android devices (`sudo apt-get install android-sdk-platform-tools-common` on Debian and Ubuntu), and your user in the `plugdev` group |
| iOS                | Xcode                                   | not supported         | not supported         |

**Android.** Install [Android Studio](https://developer.android.com/studio),
then in its SDK Manager install:

- *Android SDK Platform-Tools* (`adb`) and *Android Emulator*, plus a system
  image and an AVD (Device Manager) for `android-emu`;
- an *Android SDK Platform* and *Android SDK Build-Tools*;
- *NDK (Side by side)*, the version uno asks for (currently 30.0.16248370; it
  is set in uno's `android.uxl`, and `android.ndk.version` in `.unoconfig`
  overrides it);
- *CMake*.

The build needs a JDK, version 17 or later; the one bundled with Android Studio
works and is found by itself. Without Android Studio, the command-line tools
and any JDK 17+ work too.

Nothing else is needed: uno resizes the app's icons and unpacks native
libraries itself.

fuse-preview does not install .NET. If the `dotnet` command is missing, it
says so and shows how to install it. It runs on whichever runtime is
installed, 6 or later.

#### Installing .NET without root

On Linux, Microsoft's script installs the runtime in your home folder:

```
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0 --runtime dotnet
export DOTNET_ROOT=$HOME/.dotnet PATH=$PATH:$HOME/.dotnet   # add to your shell profile
```

fuse-preview also looks in `$DOTNET_ROOT` and the usual install folders, such
as `~/.dotnet` and `/usr/share/dotnet`, when `dotnet` is not on `PATH`.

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

`ios` and `ios-sim` need a Mac; on Windows and Linux fuse-preview refuses them.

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

Stop fuse-preview with Ctrl+C. It shuts down its servers and builds, then
exits.

On Windows, run fuse-preview in Windows Terminal, PowerShell or Command Prompt.
`npx` and the `.cmd` shim of a global install may return to the prompt (or ask
*Terminate batch job (Y/N)?*) before fuse-preview has finished stopping; wait
a moment before you close the window. In Git Bash
(mintty), Ctrl+C ends fuse-preview without that cleanup and the keys below do
not work, so start it with `winpty fuse-preview` there.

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
other programs on the network cannot fetch your project. On Windows, the first
time fuse-preview listens on the network (with `--lan`), Windows Defender
Firewall asks whether to allow `dotnet`; allow it on private networks.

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
| `d` | turn [design mode](#design-mode-and-highlighting) on or off          |
| `l`, `p`, `t`, `n` | layout bounds, frame rate counter, trigger log, network log ([debugging](#looking-inside-the-running-app)) |
| `h` | show these keys                                                      |

The **developer menu** puts every debugging feature in the app itself, so you
need no second terminal. Besides `m`, it opens by:

- shaking the device; in the iOS simulator, **Device > Shake** (Ctrl+Cmd+Z);
- the menu key; in the Android emulator, Cmd+M (Ctrl+M on Windows and Linux),
  or `adb shell input keyevent 82`;
- holding three fingers on the screen for a second.

It shows which app and device you are on, and has:

- **Restart app**: run the current UX again from a clean state, for example to
  test what the app does at startup.
- **Back button**: send the app a hardware back button press, to test back
  navigation on iPhones, which have no back button.
- Switches for **design mode** and the [debugging aids](#looking-inside-the-running-app)
  (layout bounds, frame rate counter, trigger log, network log). They work as
  the keys in the terminal do: on or off for every connected app, and the
  terminal says so. The logs still print in the terminal.
- **Elements**: the app's elements, starting at the top. Tap one to see its
  children, its properties and the data its bindings see, as
  `fuse-preview inspect` shows them.
- **JavaScript console**: run JavaScript in the app, as `fuse-preview js` does.
- **Measure performance**: the frame rate and frame times over two seconds, as
  `fuse-preview stats` measures them (with the menu drawn too).

### Design mode and highlighting

Design mode is for finding which UX made what you see. Press `d` in the
terminal where fuse-preview runs, or run `fuse-preview design on` from another
terminal. Every app then stops responding to touches and stays as it is
(animations and JavaScript keep running), and shows a banner until you press
`d` again or run `fuse-preview design off`. Apps that connect while it is on
start in design mode.

In design mode, tap an element in an app to find its UX: every app outlines
it, the terminal prints where it is (`Tapped MyCard.ux:4 (Rectangle)`), and an
editor with the [language server](#working-from-an-editor) opens the file at
that line. Of the elements under your finger, the smallest is taken, so a text
stretched across a card does not hide the icon on it; a control's own parts
(a Button's label) count as the control.

The other way round, point at a line of UX and the apps outline every element on
screen that was made from it, with its type and size, e.g. *Panel 320×56*:

```
fuse-preview highlight MainView.ux:12          # file:line:column works too
fuse-preview highlight Pages/Home.ux:30 app    # with the project, like other commands
fuse-preview highlight --clear
```

- Any element can be outlined: text, inputs, switches, images, shapes,
  panels, and your own components. A line inside a tag, or a closing tag,
  counts as the element the tag belongs to.
- An element used many times, such as a `ux:Class` or the items of an `Each`,
  gets an outline for each one on screen. The `ux:Class` line of a component
  outlines every instance of it, and a line inside the component outlines that
  element in every instance. Elements that are not on screen, such as an
  unselected page or a collapsed panel, get none.
- The label names the element as written in the UX, e.g. *MyCard 362×70*.
- A trigger, action or other element that is not drawn outlines the element
  it is in.
- The outline follows layout and animation. The apps keep the highlight when
  the UX reloads, and when design mode turns off and on again.
- Lines are those of the UX the apps last received. After you edit a file, save
  it before highlighting in it.
- The file has to be one of the project's UX files. Without a project argument,
  the file's own project is used.
- In an app that is not built with native UI, the native views inside a
  `NativeViewHost` (`WebView`, `MapView`, `VideoPlayer`, native controls) are
  drawn above the design overlay on iOS and Android, so outlines under them are
  hidden, and they still take touches.

These commands talk to the preview that is running for the project. They find
it through `build/preview/.host` (its port, written while it runs) and
`build/preview/.token`, connect on this machine only, print what the preview
did, and exit with a non-zero code if no preview is running or the command
failed. If several previews of the same project run at once
(on different `--port` values), these commands reach the one started last. Once
it stops, they reach none of them until the others are restarted.

### Working from an editor

`fuse-preview lsp` is a language server that connects an editor to the preview
running for the project of an open UX file. Without a preview it does nothing,
and it picks up a preview started later.

- **The outline follows the cursor.** In design mode, moving the cursor in a UX
  file outlines the element it is in. Unsaved edits are allowed: the element is
  found by its place in the file, so lines added or removed above it do not
  matter, but an element that is not saved yet is not outlined. It also
  highlights the tag name under the cursor and its closing tag, as XML editors
  do.
- **Tapping an element opens its UX** at the line of its tag (see
  [design mode](#design-mode-and-highlighting)). Editors that cannot open files
  for a language server show where it is in a message instead.
- **Completion, hover and go to definition for UX.** Tags complete to the
  types UX can create and the project's own `ux:Class` components; attributes
  to what the element can be given (its properties and events, inherited,
  attached like `Grid.Row` or `Clicked`, its component's `ux:Property` members,
  and `ux:` attributes); values to an enum's values or `true`/`false`; and
  `</` to the element left open. Hover shows a type's or attribute's type,
  where it is declared and its documentation, and go to definition opens a
  component's UX or a Fuse type's or property's Uno source. The types come
  from the project's last preview build (`build/preview/ux-catalog.json`), so
  a preview has to have built once; they then stay after it stops.
- **Problems show in the editor**, where they are: UX that does not compile,
  Uno code that does not build (with the automatic rebuild), and what the apps
  report while they run, such as a binding to data that is not there or a
  JavaScript error. Only problems in the project's own files are shown, and
  they go away when fixed, or when the preview stops.

**Zed.** Zed opens `.ux` files as XML with the XML extension and, in the
settings, `"file_types": { "XML": ["ux"] }`. Install the extension in
`editors/zed` with *zed: install dev extension*; Zed compiles it, so Rust has
to be installed with rustup and on the `PATH` Zed starts with (e.g. through
`~/.cargo/env` in `~/.zprofile`). Zed asks only the first XML
language server for highlights, so put fuse-preview first:

```json
"languages": {
  "XML": { "language_servers": ["fuse-preview", "..."] }
}
```

The extension runs the `fuse-preview` on your `PATH`. To run another one, such
as a build from source:

```json
"lsp": {
  "fuse-preview": {
    "binary": { "path": "/usr/local/share/dotnet/dotnet", "arguments": ["/path/to/fuse-preview.dll", "lsp"] }
  }
}
```

**VS Code.** The extension in `editors/vscode` runs `fuse-preview lsp` for
`.ux` files, and adds *Fuse Preview: Start Preview* (in a terminal, where the
keys work) and *Fuse Preview: Design Mode On/Off*. Build it with `npm install`
and `npm run package` there, and install the `.vsix` with *Extensions: Install
from VSIX...*. It works next to the Fuse Open extension, which serves Fuse
Studio. For a build from source, set `fusePreview.command` to e.g.
`["dotnet", "/path/to/fuse-preview.dll"]`.

**Other editors.** Start `fuse-preview lsp` (over stdin and stdout) for `.ux`
files. The editor has to ask for document highlights when the cursor moves, as
Zed and VS Code do. In others, ask for them on a key or a cursor-hold event.

### Looking inside the running app

Everything here is also in the app's [developer menu](#while-it-runs).
While a preview runs, these commands ask the app that connected first about
itself, from another terminal (or an editor):

```
fuse-preview tree                    # its elements
fuse-preview inspect 1/0/2           # one element, by its place in the tree
fuse-preview inspect MainView.ux:12  # or the first element made from a line
fuse-preview js "count.value"        # run JavaScript and print the result
fuse-preview js                      # a prompt, one line after another
```

- **tree** prints the elements as they are, which may differ from the UX:
  `Each` items, each use of a component (shown as `MyCard (Panel)`, as the
  preview makes a `ux:Class` from its base type), pages and what JavaScript
  added. Each line has the element's size, its UX file and line, `hidden` when
  it is, and its place, e.g. `[1/0/2]`. `--all` adds what is not drawn
  (triggers, `JavaScript`, `Each`...).
- **inspect** prints the element's layout and look (size, position, margin,
  alignment, visibility, opacity, colors, text...) and the data its bindings
  see, nearest first: an `Each` item, then the page's JavaScript exports, with
  Observables and their values. A binding takes a name from the first that has
  it.
- **js** runs in the app's JavaScript, in the global scope, so what one line
  declares the next can use. `require()` works, for FuseJS modules and the
  app's own files (`require('./data.js')`). A promise is waited for. JavaScript
  modules keep their variables to themselves, so to reach the app's data,
  require the file it is in, or inspect an element.
- `--json` (tree and inspect) prints the app's answer as JSON, for tools.

Debugging aids the apps show while they are on, each turned on and off from
the preview terminal with a key, or from another terminal:

| Key | Command | What the apps do |
| --- | --- | --- |
| `l` | `fuse-preview bounds on\|off` | Outline every element on screen, in a color for its depth, so sizes, gaps and overlaps show. The app works as usual. |
| `p` | `fuse-preview perf on\|off` | Show a frame rate counter: frames per second, average and longest frame of the last half second. |
| `t` | `fuse-preview triggers on\|off` | Print the triggers that turn on and off, e.g. `Trigger WhileTrue MainView.ux:17 (in Panel #box MainView.ux:16): on`. One that is on for less than a frame, such as a `Clicked` without animations, is not seen. |
| `n` | `fuse-preview network on\|off` | Print each request made with `fetch` or `XMLHttpRequest` when it ends: `Network: GET https://… -> 200 · 140 ms`. |

They stay on for apps that connect later. `fuse-preview stats` measures for two
seconds and prints the frame rate, the average and longest frame time, the
frames slower than 33 ms, and how many elements the app has.

The VS Code extension shows the tree as **Fuse Preview Elements** in the
Explorer: refresh it, select an element to open its UX line and outline it in
the app (in design mode), and use **Inspect** on it. **Fuse Preview: Run
JavaScript in the App** runs code; the results go to the *Fuse Preview App*
output.

### Breakpoints in JavaScript and TypeScript (iOS)

On iOS, Safari's Web Inspector debugs the app's JavaScript: breakpoints,
stepping, the call stack, and a console inside the app. It needs fuselibs with
JavaScript inspection, which preview and debug builds turn on (release builds
do not).

1. In Safari, turn on **Settings > Advanced > Show features for web
   developers**. On an iPhone, also turn on **Settings > Apps > Safari >
   Advanced > Web Inspector**.
2. With the app running, choose **Develop > (the simulator or iPhone) > Fuse**.
3. In **Sources**, the project's files are under its name, e.g.
   `MyApp/Main.ts`; inline scripts are under their UX file. Click a line number
   to set a breakpoint, or write `debugger;` in the code.

TypeScript (`.ts` files, `<TypeScript>`, and `<JavaScript Transpile="true">`)
is transpiled with a source map, so Safari shows and stops on the lines as you
wrote them. Only the JavaScript thread pauses; the app keeps drawing.

Android is not covered yet: the V8 that fuselibs ships for Android is built
without its debugger.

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

iOS targets need a Mac. List connected devices and their UDIDs with `xcrun devicectl list devices`.
Installing on a device needs code signing: fuse-preview uses the development
team set as `iOS.DevelopmentTeam` in the `.unoproj` or `ios.developmentTeam` in
`.unoconfig`, or else the first one it finds among your signing certificates.

### Connecting an installed app with a QR code

Once the preview app is installed on a device, it does not need a cable, or a
new install, to preview again, e.g. on another day or another Wi-Fi network:

```
fuse-preview android --qr        # or ios, for the app installed on an iPhone
```

This only compiles the project (no Gradle or Xcode build, so it takes seconds),
hosts the preview on the network, and prints a QR code. Open the preview app on
the device, on the same network as the computer: when it cannot connect, it
offers **Scan QR code**. It then connects, and remembers where, so it finds the
computer again next time without scanning. **Change IP** is remembered the same
way.

- `--qr` implies `--lan` and `--no-launch`, and turns off the automatic rebuild:
  new Uno code needs the app built and installed again, so run fuse-preview
  without `--qr` for that.
- The code is black on white, as scanners expect. `--qr-invert` draws it white
  on black, which suits a dark terminal better, but some scanners cannot read
  it; if scanning fails, go back to `--qr`.
- The code is for one project. An app of another project says so, rather than
  connecting.
- Android scans with Google's code scanner, which comes with Google Play
  services and needs no camera permission. iOS asks for the camera the first
  time.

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

- **Android SDK:** `android.sdk.directory` in `.unoconfig`, then
  `$ANDROID_SDK`, `$ANDROID_HOME` and `$ANDROID_SDK_ROOT`, then where Android
  Studio installs it:

  | macOS                 | Windows                     | Linux           |
  |-----------------------|-----------------------------|-----------------|
  | `~/Library/Android/sdk` | `%LOCALAPPDATA%\Android\Sdk` | `~/Android/Sdk` |

- **JDK (17 or later):** `java.jdk.directory` in `.unoconfig`, `$JAVA_HOME`,
  then Android Studio's bundled JDK, then other installed JDKs. A `$JAVA_HOME`
  older than 17 is passed over for a JDK found here, and kept only when none is
  found. A folder without `bin/javac` (a JRE) is not used.

  | macOS | Windows | Linux |
  |-------|---------|-------|
  | `/Applications/Android Studio.app/Contents/jbr/Contents/Home`, then `/Library/Java/JavaVirtualMachines` | `C:\Program Files\Android\Android Studio\jbr`, `%LOCALAPPDATA%\Android\Android Studio\jbr`, `%LOCALAPPDATA%\Programs\Android Studio\jbr`, then the JDKs in `C:\Program Files\Java`, `Eclipse Adoptium` and `Microsoft` | `~/android-studio/jbr`, `/opt/android-studio/jbr`, then `/usr/lib/jvm` and `~/.sdkman/candidates/java` |

  JDKs downloaded by IntelliJ or the JetBrains Toolbox (`~/.jdks`) are found on
  every system.
- **Xcode** (macOS): `$DEVELOPER_DIR`, then `xcode-select -p` if it points at an
  Xcode, then `/Applications/Xcode*.app`. It does not matter if `xcode-select`
  points at the Command Line Tools.

You only need to set these when they are not found. Put them in the app's
`.unoconfig` or in `~/.unoconfig`:

```
android.sdk.directory: /path/to/android/sdk
java.jdk.directory: "/Applications/Android Studio.app/Contents/jbr/Contents/Home"
```

On Windows, write the paths with forward slashes and in quotes. A `:` cannot
appear in an unquoted value, and inside quotes a backslash starts an escape:

```
android.sdk.directory: "C:/Users/me/AppData/Local/Android/Sdk"
java.jdk.directory: "C:/Program Files/Android/Android Studio/jbr"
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

**Android: the phone is not found.** Run `adb devices`. If it is not listed,
enable USB debugging on the phone and accept the prompt. On Windows, install the
phone maker's USB driver; on Linux, install the udev rules and join `plugdev`
(see [Requirements](#requirements)). A phone listed as *unauthorized* is waiting
for you to accept the prompt; one listed as *no permissions* (Linux) needs the
udev rules.

**Linux: the emulator does not start** ("/dev/kvm permission denied" or "KVM is
required"). Add yourself to the `kvm` group and log in again. In a virtual
machine, nested virtualization must be turned on.

**Android: "Android Gradle plugin requires Java 17 to run".** Gradle ran with
an older JDK. fuse-preview passes over a `$JAVA_HOME` older than 17 when it
finds a newer JDK, so none was found: install Android Studio, or a JDK 17 or
later, or set `java.jdk.directory` in `.unoconfig` (see
[Finding Android and iOS tools](#finding-android-and-ios-tools)).

**Windows: an Android build fails in a folder whose path has letters such as
é or ü.** On Windows, Android builds need the project, the Android SDK and the
JDK in paths made only of ASCII characters, for example `C:\dev\MyApp`,
`C:\Android\Sdk` and `C:\Java\jdk-17`. The Android Gradle Plugin rejects other
project paths, and the `build.bat` that uno writes is read by `cmd.exe` in the
console's OEM code page, which garbles them. fuse-preview warns before the
build when a path has such characters. With an account name like `José`, the
SDK and Android Studio's JDK are under `C:\Users\José` by default: move or
install them under an ASCII path and point `ANDROID_HOME` (and `JAVA_HOME` if
needed) at them. Setting `android.overridePathCheck` does not help: the
generated `gradle.properties` is rewritten on every build, and `build.bat`
still fails.

**Windows: "running scripts is disabled on this system" from `npx` in
PowerShell.** Run `npx.cmd fuse-preview` instead, or allow local scripts with
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.

**"You must install or update .NET to run this application".** The installed
.NET runtime is older than 6. Install a current one, see
[Requirements](#requirements).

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

1. **Tools.** The .NET 6 SDK (the version in `global.json`), plus the Android
   tools above, and Xcode on macOS. Linux distributions that ship only .NET 8
   or later (Ubuntu 24.04, current Fedora and Arch) have no 6.0 SDK; install
   it in your home folder with
   `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 6.0`
   and put it first on PATH
   (`export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH`). On
   Windows also [Git for Windows](https://gitforwindows.org): run the scripts in
   `scripts/` from Git Bash (`bash scripts/...`).
2. **uno.** Build it: run `make` in `uno/`, or `bash scripts/build.sh` where
   there is no `make` (see uno's README).
3. **fuselibs.** Build the libraries once: `npm install && npm run build` in
   `fuselibs/`. After that, fuse-preview rebuilds only the libraries that
   change.
4. **Uno runtime assemblies.** Run `bash scripts/update-uno-runtime.sh`. It fills
   `external/uno/` with the Uno standard libraries compiled for .NET
   (`UnoCore.dll`, `Uno.Collections.dll`, ...), which fuse-preview compiles
   against. uno's own build does not produce them. Run the script again after
   you update uno; `external/uno/SOURCE.txt` records which uno they came from.
5. **fuse-preview.** Build it:
   ```
   dotnet build src/FusePreview.Cli
   ```
   The program is `src/FusePreview.Cli/bin/Debug/net6.0/fuse-preview`
   (`fuse-preview.exe` on Windows); add that folder to your `PATH`, or run
   `dotnet src/FusePreview.Cli/bin/Debug/net6.0/fuse-preview.dll`. If uno is not
   at `../uno`, give its location with `-p:UnoRoot=/path/to/uno`.
6. **iOS simulator on Apple Silicon** (macOS only). fuselibs links prebuilt
   HarfBuzz and ICU libraries that have no Apple Silicon simulator build. Build
   them once with `fuselibs/scripts/build-ios-simulator.sh`.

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
check, the wire format between host and app, and the control commands. To check that real preview
apps still build, use `--build-only`, for example
`fuse-preview android ios-sim testapp --build-only`.

`.github/workflows/ci.yml` builds uno, fuselibs and fuse-preview and runs the
tests on macOS, Linux and Windows, and packs the npm package on macOS.
Repository variables choose the uno and fuselibs repositories and branches. The
`smoke` job builds the test app for Android on all three systems and for the iOS
simulator on macOS; it is off until `SMOKE_BUILDS` is `true`, because it needs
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
uno.command: /path/to/uno/bin/uno        // uno.exe on Windows
```

On Windows, quote the paths and use forward slashes, e.g.
`searchPaths.sources += "C:/Fuse/uno/lib"`.

### How it works

```
fuse-preview ──► proxy (port)       ◄── the app asks where the host is
             └─► host  (port + 1)   ◄── the app says hello, then receives bytecode
```

The app's first message to the host (`Hello`) carries the protocol version and
the token built into it. The host answers anything else with an error the app
shows, and closes the connection. Tools that control the preview
(`fuse-preview highlight`, `fuse-preview design`, editors) say hello the same
way with the control role, from this machine only: they get no UX. The host
answers their hello with `DebugLog` "connected" or an `Error` refusal, and they
send nothing before that answer. It then answers each of their messages with a
`DebugLog` when it was done or an `Error` when it was not, and passes design mode and highlights on to the apps
(`PreviewControl`). After `PreviewCommand` "subscribe", a connection gets no
more answers, only events (`PreviewEvents`): the project's problems
(`ProjectIssues`) and the elements tapped in design mode (`SourceShown`), which
apps report with `ElementSelected`. Raise `Hello.CurrentProtocol` when a change to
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
src/FusePreview.Cli/          the fuse-preview command, and 'fuse-preview lsp' (LanguageServer)
src/FusePreview.Host/         the host: proxy, build, file watching, asset sync
                                PreviewRunner     starts the proxy and host, terminal keys
                                SimulatorServer   accepts apps, broadcasts commands, design mode
                                TargetBuilds      builds each target, starts installs
                                UnoBuild          one uno build of the preview app
                                PreviewProject    the app's project as the preview builds it
                                CodeRebuilds      rebuilds and reinstalls when code changes
                                UxCompiler        compiles the UX to bytecode
                                AppSession        one connected app: hello, UX, assets
                                PreviewControl    what control tools send: highlight, design mode
                                PreviewControlClient  the control tools' side, e.g. 'highlight'
                                PreviewEvents     problems and tapped elements, for editors
                                QrCode            the QR code of --qr in the terminal
                                UxElements        the UX element at a line of a file
                                UxCatalog         the build's UX types, written for editors
                                UxLanguage        UX completion, hover and definitions
                                AppOutput         what the terminal shows
src/FusePreview.Host/Launch/  installing and starting the app (Android, iOS)
src/FusePreview.Simulator/    the UX compiler: parser, UXIL, code generation
src/FusePreview.Core/         the host side of the code shared with the app
packages/Fuse.Preview.Core/   the preview client inside the app (Uno)
packages/Outracks.Simulator/  bytecode, messages and the virtual machine (Uno)
src/FusePreview.Tests/        unit tests
editors/zed/                  the Zed extension, which runs 'fuse-preview lsp'
editors/vscode/               the VS Code extension, which runs it too
bin/fuse-preview.js           the npm launcher
lib/run.js                    finds dotnet and starts fuse-preview (launcher and index.js)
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

Two files cannot be shared, so each has a device copy in
`packages/Outracks.Simulator/Common` and a host copy in `src/FusePreview.Core`.
Change both copies together:

| File                     | Why it has two copies                                         |
|--------------------------|---------------------------------------------------------------|
| `BinaryMessage.cs`       | the device version uses Uno streams. This is the wire format. |
| `Optionals/Optional.cs`  | C# needs a method Uno has no type for, and Uno cannot split a struct with `partial` |

`Tasks.cs`, `Closure.cs` and `MissingStuff.cs` in the same folder are device only:
they stand in for .NET's tasks, lambdas and stream readers.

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

**macOS: `Killed: 9` when starting fuse-preview.** macOS cached the old code signature
for the file. In the output folder, run
`cp fuse-preview fuse-preview.tmp && mv fuse-preview.tmp fuse-preview`.

### Packaging for npm

`npm pack` and `npm publish` first run `scripts/pack.sh`, which builds what the
package contains:

- `bin/`: fuse-preview built in Release, for every system (`bin/runtimes/`
  has the Windows builds of the .NET packages uno uses), the launcher
  `bin/fuse-preview.js`, and `bin/.unoconfig` (copied from `scripts/unoconfig`),
  which tells uno where the preview packages are.
- `lib/run.js`: finds `dotnet` and starts fuse-preview with it, passing on its
  exit code, and SIGTERM and SIGHUP.
- `packages/build/`: Release builds of the preview packages. They include their
  sources, so the package does not need `packages/` itself.

Packing is for maintainers and needs bash. On Windows, use Git Bash: run
`bash scripts/pack.sh` from it, then `npm pack --ignore-scripts`, or make npm
use it with `npm config set script-shell "C:/Program Files/Git/bin/bash.exe"`.
From `cmd`, `bash` may be WSL's, which would pack with Linux tools and a
different file system.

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
