#import "QrScanner.h"
#import <AVFoundation/AVFoundation.h>

@interface FusePreviewQrScanner () <AVCaptureMetadataOutputObjectsDelegate>
@property (nonatomic, copy) void (^onCode)(NSString*);
@property (nonatomic, copy) void (^onFailed)(NSString*);
@property (nonatomic, strong) AVCaptureSession* session;
@property (nonatomic, strong) AVCaptureVideoPreviewLayer* previewLayer;
@property (nonatomic, assign) BOOL done;
@end

@implementation FusePreviewQrScanner

+ (void)scanOnCode:(void (^)(NSString*))onCode onFailed:(void (^)(NSString*))onFailed
{
	AVAuthorizationStatus status = [AVCaptureDevice authorizationStatusForMediaType:AVMediaTypeVideo];
	if (status == AVAuthorizationStatusNotDetermined)
	{
		[AVCaptureDevice requestAccessForMediaType:AVMediaTypeVideo completionHandler:^(BOOL granted) {
			dispatch_async(dispatch_get_main_queue(), ^{
				[FusePreviewQrScanner scanOnCode:onCode onFailed:onFailed];
			});
		}];
		return;
	}
	if (status != AVAuthorizationStatusAuthorized)
	{
		onFailed(@"This app may not use the camera. Allow it in Settings, then try again.");
		return;
	}

	AVCaptureDevice* camera = [AVCaptureDevice defaultDeviceWithMediaType:AVMediaTypeVideo];
	if (camera == nil)
	{
		onFailed(@"This device has no camera to scan with.");
		return;
	}

	NSError* error = nil;
	AVCaptureDeviceInput* input = [AVCaptureDeviceInput deviceInputWithDevice:camera error:&error];
	if (input == nil)
	{
		onFailed([NSString stringWithFormat:@"Could not use the camera: %@", error.localizedDescription]);
		return;
	}

	FusePreviewQrScanner* scanner = [[FusePreviewQrScanner alloc] init];
	scanner.onCode = onCode;
	scanner.onFailed = onFailed;
	scanner.session = [[AVCaptureSession alloc] init];
	[scanner.session addInput:input];

	AVCaptureMetadataOutput* output = [[AVCaptureMetadataOutput alloc] init];
	[scanner.session addOutput:output];
	[output setMetadataObjectsDelegate:scanner queue:dispatch_get_main_queue()];
	output.metadataObjectTypes = @[AVMetadataObjectTypeQRCode];

	scanner.modalPresentationStyle = UIModalPresentationFullScreen;
	[[FusePreviewQrScanner topViewController] presentViewController:scanner animated:YES completion:nil];
}

+ (UIViewController*)topViewController
{
	UIViewController* top = nil;
	for (UIWindow* window in [UIApplication sharedApplication].windows)
		if (window.isKeyWindow)
			top = window.rootViewController;
	if (top == nil)
		top = [UIApplication sharedApplication].windows.firstObject.rootViewController;
	while (top.presentedViewController != nil)
		top = top.presentedViewController;
	return top;
}

- (void)viewDidLoad
{
	[super viewDidLoad];
	self.view.backgroundColor = [UIColor blackColor];

	self.previewLayer = [AVCaptureVideoPreviewLayer layerWithSession:self.session];
	self.previewLayer.videoGravity = AVLayerVideoGravityResizeAspectFill;
	[self.view.layer addSublayer:self.previewLayer];

	UILabel* hint = [[UILabel alloc] init];
	hint.text = @"Scan the QR code fuse-preview shows";
	hint.textColor = [UIColor whiteColor];
	hint.textAlignment = NSTextAlignmentCenter;
	hint.numberOfLines = 0;
	hint.translatesAutoresizingMaskIntoConstraints = NO;
	[self.view addSubview:hint];

	UIButton* cancel = [UIButton buttonWithType:UIButtonTypeSystem];
	[cancel setTitle:@"Cancel" forState:UIControlStateNormal];
	[cancel setTitleColor:[UIColor whiteColor] forState:UIControlStateNormal];
	cancel.titleLabel.font = [UIFont systemFontOfSize:18];
	cancel.translatesAutoresizingMaskIntoConstraints = NO;
	[cancel addTarget:self action:@selector(cancel) forControlEvents:UIControlEventTouchUpInside];
	[self.view addSubview:cancel];

	UILayoutGuide* safe = self.view.safeAreaLayoutGuide;
	[NSLayoutConstraint activateConstraints:@[
		[cancel.topAnchor constraintEqualToAnchor:safe.topAnchor constant:12],
		[cancel.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:20],
		[hint.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor constant:-32],
		[hint.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor constant:20],
		[hint.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor constant:-20],
	]];
}

- (void)viewDidLayoutSubviews
{
	[super viewDidLayoutSubviews];
	self.previewLayer.frame = self.view.bounds;
}

- (void)viewDidAppear:(BOOL)animated
{
	[super viewDidAppear:animated];
	// Starting takes a moment, which the main thread must not wait for.
	AVCaptureSession* session = self.session;
	dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
		[session startRunning];
	});
}

- (void)captureOutput:(AVCaptureOutput*)output didOutputMetadataObjects:(NSArray<__kindof AVMetadataObject*>*)objects fromConnection:(AVCaptureConnection*)connection
{
	for (AVMetadataObject* object in objects)
	{
		if ([object isKindOfClass:[AVMetadataMachineReadableCodeObject class]])
		{
			NSString* text = ((AVMetadataMachineReadableCodeObject*)object).stringValue;
			if (text != nil)
			{
				[self finishWith:^{ self.onCode(text); }];
				return;
			}
		}
	}
}

- (void)cancel
{
	[self finishWith:^{ self.onFailed(nil); }];
}

- (void)finishWith:(void (^)(void))report
{
	if (self.done)
		return;
	self.done = YES;
	AVCaptureSession* session = self.session;
	dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
		[session stopRunning];
	});
	[self dismissViewControllerAnimated:YES completion:report];
}

@end
