using Uno;
using Uno.Compiler.ExportTargetInterop;

namespace Outracks.Simulator.Client
{
	// Shaking the device opens the developer menu (iOS/ShakeListener.mm). onShake is called on
	// the main thread.
	static class ShakeListener
	{
		[Foreign(Language.ObjC)]
		[Require("Source.Include", "iOS/ShakeListener.h")]
		public extern(iOS) static void Listen(Action onShake)
		@{
			dispatch_async(dispatch_get_main_queue(), ^{
				[FusePreviewShakeListener listen:onShake];
			});
		@}
	}
}
