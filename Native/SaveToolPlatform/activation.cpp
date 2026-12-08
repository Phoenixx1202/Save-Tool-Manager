#include <kernel.h>
#include "AccountActivation.h"
#include "services.h"
using namespace AccountActivation;
static Registry registry={};
template<typename T> static int Bind(int module,const char* name,T& function){
    void* ptr=nullptr;int code=sceKernelDlsym(module,name,&ptr);if(code<0)return code;
    if(!ptr)return -11010;function=reinterpret_cast<T>(ptr);return 0;
}
static int LoadRegistry(){
    static int module=-1;if(module<0){void* ptr=nullptr;module=SaveToolResolveService(0x8000001f,"/system/common/lib/libSceRegMgr.sprx","sceRegMgrGetInt",&ptr);if(module<0)return module;}
    int code;
#define BIND(member,symbol) if((code=Bind(module,symbol,registry.member))!=0)return code
    BIND(getInt,"sceRegMgrGetInt");BIND(getStr,"sceRegMgrGetStr");BIND(getBin,"sceRegMgrGetBin");
    BIND(setInt,"sceRegMgrSetInt");BIND(setStr,"sceRegMgrSetStr");BIND(setBin,"sceRegMgrSetBin");
#undef BIND
    return 0;
}
extern "C" __declspec(dllexport) int SaveToolReadActivation(int user,int* slot,int* flags,uint64_t* id,char* type,char* name){
    if(!slot||!flags||!id||!type||!name)return Invalid;
    int code=LoadRegistry();if(code)return code;Snapshot s;code=Read(registry,user,s);if(code)return code;
    *slot=s.slot;*flags=s.flags;*id=s.id;memcpy(type,s.type,17);memcpy(name,s.name,33);return 0;
}
extern "C" __declspec(dllexport) int SaveToolActivateAccount(int user,int slot,int flags,uint64_t id,const char* type,const char* name){
    if(!type||!name||strlen(type)>16||strlen(name)>31||slot<1||slot>16)return Invalid;
    int code=LoadRegistry();if(code)return code;Snapshot s={};s.user=user;s.slot=slot;s.flags=flags;s.id=id;
    strcpy(s.type,type);strcpy(s.name,name);return Activate(registry,s);
}
