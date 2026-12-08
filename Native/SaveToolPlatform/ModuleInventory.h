#pragma once
#include "ServiceResolver.h"
namespace ModuleInventory {
typedef int (*ListFn)(int*,size_t,size_t*);
inline int Read(const ServiceResolver::Api& api,int* output,size_t capacity,size_t* count) {
    *count=0;int last=ServiceResolver::Missing;bool succeeded=false;
    if(!output||!capacity||capacity>256)return ServiceResolver::Missing;
    // The public list is filtered. Internal uses the unfiltered wrapper in the
    // reference libkernel, with the same (handles, capacity, count) ABI.
    const char* names[]={"sceKernelGetModuleListInternal","sceKernelGetModuleList","sceKernelGetModuleList2"};
    for(const char* name:names) {
        void* ptr=nullptr;int rc=ServiceResolver::Missing;
        const int kernels[]={0x2001,1};
        for(int kernel:kernels) {
            ptr=nullptr;rc=api.symbol(kernel,name,&ptr);
            if(rc>=0&&ptr)break;
        }
        if(rc<0||!ptr){api.trace("enumerator-unavailable",name,rc<0?rc:ServiceResolver::Missing);last=rc<0?rc:ServiceResolver::Missing;continue;}
        int handles[256]={};size_t found=0;
        rc=reinterpret_cast<ListFn>(ptr)(handles,256,&found);
        api.trace("enumerate",name,rc);
        if(rc<0){last=rc;continue;}
        if(found>256){api.trace("invalid-count",name,ServiceResolver::Missing);return ServiceResolver::Missing;}
        api.trace("module-count",name,(int)found);succeeded=true;
        for(size_t i=0;i<found;i++) {
            if(handles[i]<=0)continue; // eboot (0) is not a service module.
            bool exists=false;for(size_t j=0;j<*count;j++)if(output[j]==handles[i])exists=true;
            if(exists)continue;
            if(*count==capacity)return ServiceResolver::Missing;
            output[(*count)++]=handles[i];
        }
        // Internal enumerates the complete inventory. Do not replace it with a
        // filtered public list; the latter is only a compatibility fallback.
        if(*count&&name==names[0])return 0;
    }
    return succeeded?0:last;
}
}
