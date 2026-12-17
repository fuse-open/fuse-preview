// Starts fuse-preview.dll with the dotnet host. fuse-preview is framework-dependent, so it
// needs a .NET runtime, version 10 or later, installed on the machine.
const fs = require("fs")
const os = require("os")
const path = require("path")
const { spawn } = require("child_process")

const dll = path.join(__dirname, "..", "bin", "fuse-preview.dll")

function isFile(file) {
    try {
        return fs.statSync(file).isFile()
    } catch {
        return false
    }
}

// The places .NET installs itself, after PATH. Installers do not always put dotnet on
// PATH (dotnet-install.sh, or a terminal opened before the install), and PATH may contain
// a folder that only has a "dotnet" directory, such as /usr/share.
function dotnetCandidates(platform, env, home) {
    const exe = platform === "win32" ? "dotnet.exe" : "dotnet"
    const dirs = (env.PATH || env.Path || "")
        .split(platform === "win32" ? ";" : ":")
        .map(dir => dir.replace(/^"(.*)"$/, "$1"))
        .filter(dir => dir)

    if (env.DOTNET_ROOT)
        dirs.push(env.DOTNET_ROOT)

    if (platform === "win32") {
        if (env.ProgramFiles)
            dirs.push(path.join(env.ProgramFiles, "dotnet"))
        if (env.LOCALAPPDATA)
            dirs.push(path.join(env.LOCALAPPDATA, "Microsoft", "dotnet"))
    } else {
        dirs.push(path.join(home, ".dotnet"))
        if (platform === "darwin")
            dirs.push("/usr/local/share/dotnet", "/opt/homebrew/opt/dotnet/libexec", "/usr/local/opt/dotnet/libexec")
        else
            dirs.push("/usr/share/dotnet", "/usr/lib/dotnet", "/usr/lib64/dotnet")
    }

    return dirs.map(dir => path.join(dir, exe))
}

function findDotnet() {
    return dotnetCandidates(process.platform, process.env, os.homedir()).find(isFile)
}

function installHelp(platform) {
    const lines = ["fuse-preview needs the .NET runtime, version 10 or later, but the 'dotnet' command was not found.", ""]

    if (platform === "win32") {
        lines.push("Install it with:", "    winget install Microsoft.DotNet.Runtime.10")
    } else if (platform === "darwin") {
        lines.push("Install it with Homebrew:", "    brew install dotnet")
    } else {
        lines.push(
            "Install it with your package manager, for example:",
            "    sudo apt-get install -y dotnet-runtime-10.0    # Ubuntu, or Debian with Microsoft's feed",
            "    sudo dnf install dotnet-runtime-10.0            # Fedora",
            "or without root:",
            "    curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime dotnet",
            "    export DOTNET_ROOT=$HOME/.dotnet PATH=$PATH:$HOME/.dotnet")
    }

    lines.push(
        "",
        "Or download it from https://dotnet.microsoft.com/download.",
        "Then open a new terminal. If .NET is installed somewhere fuse-preview does not look, set DOTNET_ROOT to its folder.")
    return lines.join("\n")
}

// The exit code to report for the child: its own, or 128 + the signal number if a signal
// killed it, as shells do, so a killed build never looks like a success.
function exitCode(code, signal) {
    if (code !== null && code !== undefined)
        return code
    return 128 + (os.constants.signals[signal] || 1)
}

// Runs fuse-preview with args and resolves to its exit code. forwardSignals passes SIGINT,
// SIGTERM and SIGHUP on to it, for the command line launcher only: a library must not take over
// its host's signal handling.
function run(args, { forwardSignals = false } = {}) {
    const dotnet = findDotnet()
    if (!dotnet) {
        console.error(installHelp(process.platform))
        return Promise.resolve(127)
    }

    const child = spawn(dotnet, [dll, ...args], { stdio: "inherit" })

    const forwarded = []
    if (forwardSignals && process.platform === "win32") {
        // Windows delivers Ctrl+C to the entire console. Wait for the host to clean up.
        // Sending it a second SIGINT via child.kill would terminate it immediately.
        const wait = () => {}
        process.on("SIGINT", wait)
        forwarded.push(["SIGINT", wait])
    } else if (forwardSignals) {
        for (const signal of ["SIGINT", "SIGTERM", "SIGHUP"]) {
            const forward = () => child.kill(signal)
            process.on(signal, forward)
            forwarded.push([signal, forward])
        }
    }

    return new Promise(resolve => {
        const done = code => {
            for (const [signal, forward] of forwarded)
                process.off(signal, forward)
            resolve(code)
        }
        child.on("error", e => {
            console.error(`Could not start ${dotnet}: ${e.message}`)
            done(127)
        })
        child.on("exit", (code, signal) => done(exitCode(code, signal)))
    })
}

module.exports = run
module.exports.dotnetCandidates = dotnetCandidates
module.exports.exitCode = exitCode
