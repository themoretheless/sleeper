#import <Foundation/Foundation.h>
#import <dlfcn.h>
#import <objc/message.h>
#import <objc/runtime.h>

#import "CSleeper.h"

static id gClient = nil;
static unsigned long long gKeyboardID = 0;
static int gLoaded = 0;

static void sleeper_kb_load(void) {
    if (gLoaded) {
        return;
    }
    gLoaded = 1;

    dlopen("/System/Library/PrivateFrameworks/CoreBrightness.framework/CoreBrightness", RTLD_NOW);

    Class cls = NSClassFromString(@"KeyboardBrightnessClient");
    if (cls == Nil) {
        return;
    }

    SEL allocSel = sel_registerName("alloc");
    SEL initSel = sel_registerName("init");
    id client = ((id (*)(id, SEL))objc_msgSend)((id)cls, allocSel);
    if (client == nil) {
        return;
    }
    client = ((id (*)(id, SEL))objc_msgSend)(client, initSel);
    if (client == nil) {
        return;
    }

    SEL idsSel = sel_registerName("copyKeyboardBacklightIDs");
    if (![client respondsToSelector:idsSel]) {
        return;
    }
    NSArray *ids = ((id (*)(id, SEL))objc_msgSend)(client, idsSel);
    if (ids == nil || ![ids isKindOfClass:[NSArray class]] || [ids count] == 0) {
        return;
    }
    NSNumber *first = [ids objectAtIndex:0];
    gKeyboardID = [first unsignedLongLongValue];
    gClient = client;
}

int sleeper_kb_supported(void) {
    sleeper_kb_load();
    return (gClient != nil && gKeyboardID != 0) ? 1 : 0;
}

double sleeper_kb_brightness(void) {
    sleeper_kb_load();
    if (gClient == nil || gKeyboardID == 0) {
        return -1.0;
    }
    SEL selector = sel_registerName("brightnessForKeyboard:");
    if (![gClient respondsToSelector:selector]) {
        return -1.0;
    }
    float value = ((float (*)(id, SEL, unsigned long long))objc_msgSend)(gClient, selector, gKeyboardID);
    return (double)value;
}

int sleeper_kb_set(double value) {
    sleeper_kb_load();
    if (gClient == nil || gKeyboardID == 0) {
        return 0;
    }
    SEL selector = sel_registerName("setBrightness:forKeyboard:");
    if (![gClient respondsToSelector:selector]) {
        return 0;
    }
    BOOL ok = ((BOOL (*)(id, SEL, float, unsigned long long))objc_msgSend)(gClient, selector, (float)value, gKeyboardID);
    return ok ? 1 : 0;
}
