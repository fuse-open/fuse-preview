using Uno;
using Uno.Compiler.ExportTargetInterop;

namespace Outracks.Simulator.Client
{
	// Scans a QR code with the camera, for the code 'fuse-preview --qr' shows. Android uses
	// Google's code scanner (Google Play services), which shows its own scanning screen and
	// needs no camera permission; iOS a camera screen of its own (iOS/QrScanner.mm). onCode gets
	// the code's text; onFailed why there is none, or null when the user cancelled. Either may
	// be called on another thread.
	static class QrScanner
	{
		public static void Scan(Action<string> onCode, Action<string> onFailed)
		{
			if defined(Android)
				ScanAndroid(onCode, onFailed);
			else if defined(iOS)
				ScanIos(onCode, onFailed);
			else
				onFailed("Scanning a QR code needs the camera of an Android or iOS device.");
		}

		[Foreign(Language.Java)]
		[Require("Gradle.Dependency.Implementation", "com.google.android.gms:play-services-code-scanner:16.1.0")]
		extern(Android) static void ScanAndroid(Action<string> onCode, Action<string> onFailed)
		@{
			com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions options =
				new com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions.Builder()
					.setBarcodeFormats(com.google.mlkit.vision.barcode.common.Barcode.FORMAT_QR_CODE)
					.build();
			com.google.mlkit.vision.codescanner.GmsBarcodeScanning.getClient(com.fuse.Activity.getRootActivity(), options)
				.startScan()
				.addOnSuccessListener(new com.google.android.gms.tasks.OnSuccessListener<com.google.mlkit.vision.barcode.common.Barcode>() {
					public void onSuccess(com.google.mlkit.vision.barcode.common.Barcode barcode) {
						String value = barcode.getRawValue();
						onCode.run(value != null ? value : "");
					}
				})
				.addOnCanceledListener(new com.google.android.gms.tasks.OnCanceledListener() {
					public void onCanceled() {
						onFailed.run(null);
					}
				})
				.addOnFailureListener(new com.google.android.gms.tasks.OnFailureListener() {
					public void onFailure(Exception e) {
						// Leaving the scanner with Back is reported as an internal error, not as cancelled.
						int code = e instanceof com.google.mlkit.common.MlKitException
							? ((com.google.mlkit.common.MlKitException)e).getErrorCode()
							: -1;
						if (code == com.google.mlkit.common.MlKitException.CODE_SCANNER_CANCELLED
							|| code == com.google.mlkit.common.MlKitException.INTERNAL) {
							onFailed.run(null);
							return;
						}
						String message = e.getMessage();
						boolean unavailable = code == com.google.mlkit.common.MlKitException.CODE_SCANNER_UNAVAILABLE
							|| code == com.google.mlkit.common.MlKitException.CODE_SCANNER_GOOGLE_PLAY_SERVICES_VERSION_TOO_OLD;
						onFailed.run("Could not scan: " + (message != null ? message : e.toString())
							+ (unavailable ? "\nThe scanner comes with Google Play services, which this device needs, up to date." : ""));
					}
				});
		@}

		[Foreign(Language.ObjC)]
		[Require("Source.Include", "iOS/QrScanner.h")]
		[Require("Xcode.Framework", "AVFoundation")]
		extern(iOS) static void ScanIos(Action<string> onCode, Action<string> onFailed)
		@{
			dispatch_async(dispatch_get_main_queue(), ^{
				[FusePreviewQrScanner scanOnCode:onCode onFailed:onFailed];
			});
		@}
	}
}
