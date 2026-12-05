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

// MARK: - Night Shift

typedef struct {
    unsigned char enabled;
    unsigned char active;
    unsigned char scheduleActive;
    int mode;
    int window1Start;
    int window1End;
    int window2Start;
    int window2End;
    unsigned long long unknown;
    unsigned char flag;
} SleeperBlueLightStatus;

static id sleeper_ns_client(void) {
    static id client = nil;
    static int loaded = 0;
    if (loaded) {
        return client;
    }
    loaded = 1;
    dlopen("/System/Library/PrivateFrameworks/CoreBrightness.framework/CoreBrightness", RTLD_NOW);
    Class cls = NSClassFromString(@"CBBlueLightClient");
    if (cls == Nil) {
        return nil;
    }
    id instance = ((id (*)(id, SEL))objc_msgSend)((id)cls, sel_registerName("alloc"));
    if (instance == nil) {
        return nil;
    }
    instance = ((id (*)(id, SEL))objc_msgSend)(instance, sel_registerName("init"));
    if (instance == nil || ![instance respondsToSelector:sel_registerName("getBlueLightStatus:")]) {
        return nil;
    }
    client = instance;
    return client;
}

int sleeper_ns_supported(void) {
    return sleeper_ns_client() != nil ? 1 : 0;
}

int sleeper_ns_enabled(void) {
    id client = sleeper_ns_client();
    if (client == nil) {
        return -1;
    }
    SleeperBlueLightStatus status;
    memset(&status, 0, sizeof(status));
    BOOL ok = ((BOOL (*)(id, SEL, void *))objc_msgSend)(client,
                                                        sel_registerName("getBlueLightStatus:"),
                                                        &status);
    if (!ok) {
        return -1;
    }
    // `enabled` only says the feature exists; `active` is the switch that is really applied.
    return status.active ? 1 : 0;
}

double sleeper_ns_strength(void) {
    id client = sleeper_ns_client();
    if (client == nil || ![client respondsToSelector:sel_registerName("getStrength:")]) {
        return -1.0;
    }
    float value = -1.0f;
    BOOL ok = ((BOOL (*)(id, SEL, float *))objc_msgSend)(client, sel_registerName("getStrength:"), &value);
    if (!ok) {
        return -1.0;
    }
    return (double)value;
}

int sleeper_ns_set(int enabled, double strength) {
    id client = sleeper_ns_client();
    if (client == nil) {
        return 0;
    }
    if (strength >= 0 && [client respondsToSelector:sel_registerName("setStrength:commit:")]) {
        ((BOOL (*)(id, SEL, float, BOOL))objc_msgSend)(client,
                                                       sel_registerName("setStrength:commit:"),
                                                       (float)strength, YES);
    }
    if ([client respondsToSelector:sel_registerName("setEnabled:")]) {
        ((BOOL (*)(id, SEL, BOOL))objc_msgSend)(client, sel_registerName("setEnabled:"), enabled ? YES : NO);
    }
    return 1;
}
