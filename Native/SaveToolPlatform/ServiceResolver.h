#pragma once
#include <stddef.h>
#include <stdint.h>

// Runtime module handles are not sysmodule IDs. Resolve an existing export
// first, then let Sysmodule load its dependencies before a direct-file fallback.
// In particular, loading a newer firmware SPRX directly from an older title can
// fail with ESDKVERSION (0x80020063). No firmware offsets or raw syscalls here.
namespace ServiceResolver {
static const int Missing = -12001;
struct Api {
    int (*list)(int*, size_t, size_t*);
    int (*symbol)(int, const char*, void**);
    int (*load)(const char*);
    void (*trace)(const char*, const char*, int);
};
inline int Find(const Api& api, const char* symbol, void** address) {
    *address=nullptr;
    int handles[256]={}; size_t count=0;
    int rc=api.list(handles,256,&count);
    if(rc<0||count>256){api.trace("inventory-failed",symbol,rc<0?rc:Missing);return rc<0?rc:Missing;}
    int last=Missing;
    for(size_t i=0;i<count;i++) {
        void* found=nullptr;
        if(handles[i]<=0)continue;
        int code=api.symbol(handles[i],symbol,&found);
        if(code>=0&&found) {
            *address=found;return handles[i];
        }
        last=code<0?code:Missing;
    }
    api.trace("export-not-found",symbol,last);
    return Missing;
}
inline int ManagedHandle(const Api& api,int manager,uint32_t id,const char* symbol,void** address) {
    *address=nullptr;void* getter=nullptr;
    if(manager<0||api.symbol(manager,"sceSysmoduleGetModuleHandleInternal",&getter)<0||!getter)return Missing;
    int handle=-1;
    int rc=reinterpret_cast<int(*)(uint32_t,int*)>(getter)(id,&handle);
    api.trace("module-handle",symbol,rc);
    if(rc<0||handle<=0)return rc<0?rc:Missing;
    rc=api.symbol(handle,symbol,address);
    api.trace("resolve-managed",symbol,rc);
    if(rc<0||!*address){*address=nullptr;return rc<0?rc:Missing;}
    return handle;
}
inline int Resolve(const Api& api, uint32_t id, const char* path,
                   const char* symbol, void** address) {
    int handle=Find(api,symbol,address);
    if(handle>=0){api.trace("existing",symbol,handle);return handle;}
    void* loader=nullptr;
    int manager=Find(api,"sceSysmoduleLoadModuleInternal",&loader);
    if(manager<0) {
        manager=api.load("/system/common/lib/libSceSysmodule.sprx");
        api.trace("load-manager","libSceSysmodule",manager);
        if(manager>=0) {
            int rc=api.symbol(manager,"sceSysmoduleLoadModuleInternal",&loader);
            if(rc<0)loader=nullptr;
        }
    }
    if(loader) {
        handle=ManagedHandle(api,manager,id,symbol,address);
        if(handle>=0)return handle;
        int rc=reinterpret_cast<int(*)(uint32_t)>(loader)(id);
        api.trace("sysmodule",symbol,rc);
        // Get the actual module handle; neither id nor loader success (0) is it.
        handle=ManagedHandle(api,manager,id,symbol,address);
        if(handle>=0)return handle;
        handle=Find(api,symbol,address);
        if(handle>=0)return handle;
        // Do not force-load the file after managed loading refused it, or after
        // it loaded without the required export. Dependencies may be unresolved.
        return rc<0?rc:Missing;
    }
    handle=api.load(path);
    api.trace("load-file",path,handle);
    if(handle<0){*address=nullptr;return handle;}
    int rc=api.symbol(handle,symbol,address);
    api.trace("resolve",symbol,rc);
    if(rc<0||!*address){*address=nullptr;return rc<0?rc:Missing;}
    return handle;
}
}
