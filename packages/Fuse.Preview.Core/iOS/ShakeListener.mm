#import "ShakeListener.h"
#import <UIKit/UIKit.h>
#import <objc/runtime.h>

// Shakes go up the responder chain to the window, whose motionEnded:withEvent: is replaced by
// one that calls back first, then does what it did before.

static void (^_onShake)(void);
static IMP _original;

static void MotionEnded(id self, SEL _cmd, UIEventSubtype motion, UIEvent* event)
{
	if (motion == UIEventSubtypeMotionShake && _onShake != nil)
		_onShake();
	if (_original != NULL)
		((void (*)(id, SEL, UIEventSubtype, UIEvent*))_original)(self, _cmd, motion, event);
}

@implementation FusePreviewShakeListener

+ (void)listen:(void (^)(void))onShake
{
	_onShake = [onShake copy];

	static dispatch_once_t once;
	dispatch_once(&once, ^{
		Class window = [UIWindow class];
		SEL selector = @selector(motionEnded:withEvent:);
		// UIWindow may only inherit it from UIResponder; then it gets one of its own.
		Method inherited = class_getInstanceMethod(window, selector);
		IMP original = method_getImplementation(inherited);
		if (class_addMethod(window, selector, (IMP)MotionEnded, method_getTypeEncoding(inherited)))
			_original = original;
		else
			_original = method_setImplementation(class_getInstanceMethod(window, selector), (IMP)MotionEnded);
	});
}

@end
