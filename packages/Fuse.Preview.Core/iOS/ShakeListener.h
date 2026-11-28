#import <Foundation/Foundation.h>

// Calls back when the device is shaken (Device > Shake, Ctrl+Cmd+Z, in the simulator), for the
// preview's developer menu.
@interface FusePreviewShakeListener : NSObject
+ (void)listen:(void (^)(void))onShake;
@end
