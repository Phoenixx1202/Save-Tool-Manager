#include <kernel.h>
#include <fcntl.h>
#include <stdio.h>
#include "ServiceResolver.h"
#include "ModuleInventory.h"
#include "services.h"

void SaveToolServiceTrace(const char* stage,const char* symbol,int result) {
    char line[384];
    int n=snprintf(line,sizeof(line),"[STM services] %s %s rc=0x%08x\n",stage,symbol,(unsigned)result);
    if(n<=0)return;
    int fd=sceKernelOpen("/data/SaveToolManager/services.log",O_WRONLY|O_CREAT|O_APPEND,0666);
    if(fd>=0){sceKernelWrite(fd,line,(size_t)n<sizeof(line)?(size_t)n:sizeof(line)-1);sceKernelClose(fd);}
}
static int Symbol(int module,const char* name,void** address) {
    return sceKernelDlsym((SceKernelModule)module,name,address);
}
static int List(int* handles,size_t capacity,size_t* count) {
    const ServiceResolver::Api api={nullptr,Symbol,nullptr,SaveToolServiceTrace};
    return ModuleInventory::Read(api,handles,capacity,count);
}
static int Load(const char* path) {
    int started=0;return sceKernelLoadStartModule(path,0,nullptr,0,nullptr,&started);
}
int SaveToolResolveService(uint32_t id,const char* path,const char* symbol,void** address) {
    const ServiceResolver::Api api={List,Symbol,Load,SaveToolServiceTrace};
    return ServiceResolver::Resolve(api,id,path,symbol,address);
}

// Read-only binding probe. Never invokes launch, exit, or registry writes.
extern "C" __declspec(dllexport) int SaveToolProbeServices() {
    SaveToolServiceTrace("startup","resolver-1.001.002",0);
    struct Probe{uint32_t id;const char* path;const char* symbol;};
    const Probe probes[]={
        {0x80000010,"/system/common/lib/libSceSystemService.sprx","sceSystemServiceLoadExec"},
        {0x80000010,"/system/common/lib/libSceSystemService.sprx","sceSystemServiceLaunchApp"},
        {0x80000011,"/system/common/lib/libSceUserService.sprx","sceUserServiceGetUserName"},
        {0x8000001f,"/system/common/lib/libSceRegMgr.sprx","sceRegMgrGetInt"}
    };
    int failed=0;
    for(const auto& probe:probes){void* ptr=nullptr;int rc=SaveToolResolveService(probe.id,probe.path,probe.symbol,&ptr);SaveToolServiceTrace("probe",probe.symbol,rc);if(rc<0||!ptr)failed++;}
    return failed;
}
