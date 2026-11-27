#import <UIKit/UIKit.h>

// A full-screen camera view that reads one QR code; see QrScanner.uno.
@interface FusePreviewQrScanner : UIViewController

// Asks for the camera if it has not been asked yet. Exactly one of the blocks is called, on
// the main thread; onFailed with nil when the user cancels.
+ (void)scanOnCode:(void (^)(NSString*))onCode onFailed:(void (^)(NSString*))onFailed;

@end
