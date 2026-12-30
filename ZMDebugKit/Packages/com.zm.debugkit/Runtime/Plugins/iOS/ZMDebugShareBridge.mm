#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>

@interface ZMDebugKitShareItemSource : NSObject <UIActivityItemSource>
@property (nonatomic, strong) id shareItem;
@property (nonatomic, copy) NSString* shareSubject;
@end

@implementation ZMDebugKitShareItemSource

- (instancetype)initWithItem:(id)item subject:(NSString*)subject
{
    self = [super init];
    if (self != nil) {
        _shareItem = item;
        _shareSubject = [subject copy];
    }
    return self;
}

#if !__has_feature(objc_arc)
- (void)dealloc
{
    [_shareItem release];
    [_shareSubject release];
    [super dealloc];
}
#endif

- (id)activityViewControllerPlaceholderItem:(UIActivityViewController*)activityViewController
{
    return self.shareItem;
}

- (id)activityViewController:(UIActivityViewController*)activityViewController itemForActivityType:(UIActivityType)activityType
{
    return self.shareItem;
}

- (NSString*)activityViewController:(UIActivityViewController*)activityViewController subjectForActivityType:(UIActivityType)activityType
{
    return self.shareSubject;
}

@end

extern "C" {

// 使用 int (1/0) 替代 C++ bool，彻底消除 ARM64 IL2CPP P/Invoke 1-byte vs 4-byte 返回值 ABI 不匹配
int ZMDebugKit_ShareLogFile(const char* filePath, const char* subject, const char* fallbackText)
{
    @autoreleasepool {
        NSString* subjectStr = nil;
        if (subject != nullptr && strlen(subject) > 0) {
            subjectStr = [NSString stringWithUTF8String:subject];
        }
        if (subjectStr == nil || subjectStr.length == 0) {
            subjectStr = @"ZMDebugKit Log";
        }

        id primaryItem = nil;
        if (filePath != nullptr && strlen(filePath) > 0) {
            NSString* pathStr = [NSString stringWithUTF8String:filePath];
            if (pathStr != nil && [[NSFileManager defaultManager] fileExistsAtPath:pathStr]) {
                primaryItem = [NSURL fileURLWithPath:pathStr];
            }
        }
        if (primaryItem == nil && fallbackText != nullptr && strlen(fallbackText) > 0) {
            NSString* textStr = [NSString stringWithUTF8String:fallbackText];
            if (textStr != nil) {
                primaryItem = textStr;
            }
        }
        if (primaryItem == nil) {
            return 0;
        }

        ZMDebugKitShareItemSource* itemSource = [[ZMDebugKitShareItemSource alloc] initWithItem:primaryItem subject:subjectStr];
#if !__has_feature(objc_arc)
        [itemSource autorelease];
#endif
        NSArray* items = @[itemSource];

        dispatch_async(dispatch_get_main_queue(), ^{
            UIWindow* keyWindow = nil;
            UIViewController* rootVC = nil;
            UIApplication* app = [UIApplication sharedApplication];
            if (@available(iOS 13.0, *)) {
                for (UIScene* scene in app.connectedScenes) {
                    if ([scene isKindOfClass:[UIWindowScene class]]
                        && scene.activationState == UISceneActivationStateForegroundActive) {
                        UIWindowScene* ws = (UIWindowScene*)scene;
                        for (UIWindow* w in ws.windows) {
                            if (w.isKeyWindow && w.rootViewController != nil) {
                                keyWindow = w;
                                rootVC = w.rootViewController;
                                break;
                            }
                        }
                    }
                    if (rootVC != nil) break;
                }
                if (rootVC == nil) {
                    for (UIScene* scene in app.connectedScenes) {
                        if ([scene isKindOfClass:[UIWindowScene class]]) {
                            UIWindowScene* ws = (UIWindowScene*)scene;
                            for (UIWindow* w in ws.windows) {
                                if (w.rootViewController != nil) {
                                    keyWindow = w;
                                    rootVC = w.rootViewController;
                                    break;
                                }
                            }
                        }
                        if (rootVC != nil) break;
                    }
                }
            }
            if (rootVC == nil) {
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
                keyWindow = app.keyWindow;
                rootVC = keyWindow.rootViewController;
#pragma clang diagnostic pop
            }
            if (rootVC == nil) {
                return;
            }
            while (rootVC.presentedViewController != nil && !rootVC.presentedViewController.isBeingDismissed) {
                rootVC = rootVC.presentedViewController;
            }

            UIActivityViewController* activityVC = [[UIActivityViewController alloc] initWithActivityItems:items applicationActivities:nil];
#if !__has_feature(objc_arc)
            [activityVC autorelease];
#endif
            if (activityVC.popoverPresentationController != nil) {
                UIView* anchorView = (rootVC.view != nil && rootVC.view.window != nil) ? rootVC.view : keyWindow;
                if (anchorView == nil) {
                    return;
                }
                activityVC.popoverPresentationController.sourceView = anchorView;
                activityVC.popoverPresentationController.sourceRect = CGRectMake(
                    CGRectGetMidX(anchorView.bounds),
                    CGRectGetMidY(anchorView.bounds),
                    1.0f,
                    1.0f);
                activityVC.popoverPresentationController.permittedArrowDirections = 0;
            }
            [rootVC presentViewController:activityVC animated:YES completion:nil];
        });

        return 1;
    }
}

}
