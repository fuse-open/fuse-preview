# fuse-preview

Preview and hot reload for Fuse apps, ported out of fuse X Studio so it does not
depend on Xamarin.Mac.

## Status

Phase 0 (port). `FusePreview.Core`, `FusePreview.Protocol` and
`FusePreview.Simulator` compile; `FusePreview.Host` is in progress.

## Layout

```
src/FusePreview.Core/        Studio's common core (I/O, Optionals, pipes)
src/FusePreview.Protocol/    IPC + preview protocol messages
src/FusePreview.Simulator/   host-side UX compiler: Parser, UXIL, CodeGeneration, Bytecode
src/FusePreview.Host/        preview service: host, proxy, watcher, build driver
packages/Fuse.Preview.Core/  device Uno package (preview client)
packages/Outracks.Simulator/ device Uno packages (runtime, Uno-dialect copies)
```

`src/FusePreview.Simulator` holds **host** copies of the shared sources with BCL
usings; the Uno-dialect originals live under `packages/` so the device build keeps
compiling.

## Building

Requires .NET 6 and a built `uno` (`uno/bin`). `external/uno` holds the Uno CIL
assemblies, copied from a `-t=dotnet` app bundle's `MonoBundle`.
