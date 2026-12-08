#include <kernel.h>
#include <stdint.h>
#include <stddef.h>
#include <string.h>
#include <user_service.h>
#include <system_service.h>
#include "services.h"

// Same exit path as Spectrum: ask SystemService to return to the PS5 home screen.
extern "C" __declspec(dllexport) int SaveToolExitToHome()
{
    static decltype(&sceSystemServiceLoadExec) loadExec=nullptr;
    if(!loadExec){
        void* address=nullptr;int code=SaveToolResolveService(0x80000010,"/system/common/lib/libSceSystemService.sprx","sceSystemServiceLoadExec",&address);
        if(code<0)return code;if(!address)return -10003;loadExec=reinterpret_cast<decltype(loadExec)>(address);
    }
    SaveToolServiceTrace("call","sceSystemServiceLoadExec",0);
    int result=loadExec("exit",nullptr);
    SaveToolServiceTrace("returned","sceSystemServiceLoadExec",result);return result;
}

extern "C" __declspec(dllexport) int SaveToolReadUserName(int user,char* output,int capacity)
{
    if(user<=0||user==255||!output||capacity<2)return -10001;
    output[0]=0;
    static int module=-1;static decltype(&sceUserServiceGetUserName) readName=nullptr;
    if(!readName){
        void* address=nullptr;int code=SaveToolResolveService(0x80000011,"/system/common/lib/libSceUserService.sprx","sceUserServiceGetUserName",&address);
        module=code;
        if(code<0)return code;if(!address)return -10003;readName=reinterpret_cast<decltype(readName)>(address);
    }
    int result=readName(user,output,(size_t)capacity);
    if(result==SCE_USER_SERVICE_ERROR_NOT_INITIALIZED){
        void* address=nullptr;int code=sceKernelDlsym(module,"sceUserServiceInitialize",&address);
        if(code<0)return code;if(!address)return -10003;
        auto initialize=reinterpret_cast<decltype(&sceUserServiceInitialize)>(address);
        code=initialize(nullptr);
        if(code<0&&code!=SCE_USER_SERVICE_ERROR_ALREADY_INITIALIZED)return code;
        result=readName(user,output,(size_t)capacity);
    }
    output[capacity-1]=0;return result;
}

// Same SystemService ABI as SpectrumConsoleApplications. Keep SDK declarations
// inside the native plugin instead of conflicting with IL2CPP's generated C ABI.
struct LaunchContext {
    uint32_t size, user, options;
    uint64_t crashReport;
    uint32_t checkFlag;
    const char** argv;
};
static_assert(sizeof(LaunchContext) == 40, "PS5 launch context size");
static_assert(offsetof(LaunchContext, crashReport) == 16, "PS5 launch context alignment");
static_assert(offsetof(LaunchContext, argv) == 32, "PS5 launch argv offset");
typedef int (*LaunchFn)(const char*, const char**, LaunchContext*);

extern "C" __declspec(dllexport) int DuskLaunchInstalledTitle(const char* title, int user)
{
    if (!title || strlen(title) != 9 ||
        strncmp(title, "PPSA", 4)) return -10001;
    for (int i=4; i<9; ++i) if (title[i]<'0' || title[i]>'9') return -10001;
    if (user<=0 || user==255) return -10002;
    // Managed caller serializes requests on Unity's main thread.
    static LaunchFn launch=nullptr;
    if (!launch) {
        void* address=nullptr;
        int code=SaveToolResolveService(0x80000010,"/system/common/lib/libSceSystemService.sprx","sceSystemServiceLaunchApp",&address);
        if (code<0) return code;
        if (!address) return -10003;
        launch=reinterpret_cast<LaunchFn>(address);
    }
    LaunchContext context={};
    context.size=sizeof(context);
    context.user=static_cast<uint32_t>(user);
    int result=launch(title,nullptr,&context);
    SaveToolServiceTrace("returned","sceSystemServiceLaunchApp",result);return result;
}
