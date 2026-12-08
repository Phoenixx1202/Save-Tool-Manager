#include <kernel.h>
#include <fcntl.h>
#include <stdint.h>
#include <string.h>
#include <stddef.h>
#include <stdio.h>
#include <stdlib.h>

// Only private working copies may be mounted or have their metadata changed.
// ABI references: ps5-sd-tool sd.h and garlic-worker savedata.c (PS5PARAM).
static const char* mountPoint="/data/SaveToolManager/import-mount";
static char mountedImage[192]={};
static int mountHandle=-1,fsModule=-1;
typedef int(*Ioctl)(int,unsigned long,void*);
static Ioctl ioctlCall=nullptr;
static bool diagnosticStarted=false;
static int nativeErrno(){void* p=nullptr;if(sceKernelDlsym((SceKernelModule)0x2001,"__error",&p)<0||!p)sceKernelDlsym((SceKernelModule)1,"__error",&p);return p?*reinterpret_cast<int*(*)()>(p)():0;}
static void trace(const char* stage,const char* device,unsigned command,int rc,uint64_t output=0){
    int error=rc==-1?nativeErrno():0;
    char line[320];int n=snprintf(line,sizeof(line),"[STM] %s dev=%s cmd=%08x rc=%d hex=%08x errno=%d out=%llu\n",stage,device?device:"-",command,rc,(unsigned)rc,error,(unsigned long long)output);
    int fd=sceKernelOpen("/data/SaveToolManager/import-native.log",O_WRONLY|O_CREAT|O_APPEND,0666);
    if(fd>=0){if(n>0)sceKernelWrite(fd,line,(size_t)n<sizeof(line)?(size_t)n:sizeof(line)-1);sceKernelClose(fd);}
}
struct MountOptions { uint8_t reserved; const char* budget; };
struct UnmountOptions { uint8_t reserved; };
static_assert(offsetof(MountOptions,budget)==8,"mount ABI");
static bool working(const char* path){
    const char* prefix="/data/SaveToolManager/import-work/";
    if(!path||strncmp(path,prefix,strlen(prefix)))return false;
    const char* id=path+strlen(prefix);
    for(int i=0;i<32;i++)if(!id[i]||!((id[i]>='0'&&id[i]<='9')||(id[i]>='a'&&id[i]<='f')))return false;
    return !strcmp(id+32,"/save.img");
}
static int kernelSymbol(const char* name,void** out){
    *out=nullptr;if(sceKernelDlsym((SceKernelModule)0x2001,name,out)>=0&&*out)return 0;
    *out=nullptr;return sceKernelDlsym((SceKernelModule)1,name,out);
}
static int initIoctl(){
    if(ioctlCall)return 0;void* p=nullptr;
    if(kernelSymbol("_ioctl",&p)<0||!p)kernelSymbol("ioctl",&p);
    if(!p)return -11001;ioctlCall=reinterpret_cast<Ioctl>(p);return 0;
}
static void* fsSymbol(const char* name){
    // This is a privileged VSH library, not a common library. The console keeps
    // it under /system/priv/lib (also used by Garlic's explicit module loader).
    if(fsModule<0){
        const char* path="/system/priv/lib/libSceFsInternalForVsh.sprx";
        int started=0;fsModule=sceKernelLoadStartModule(path,0,nullptr,0,nullptr,&started);
        trace("load-fs",path,0,fsModule,(uint32_t)started);
    }
    if(fsModule<0)return nullptr;
    void* p=nullptr;int rc=sceKernelDlsym(fsModule,name,&p);
    trace("resolve-fs",name,0,rc,p?1:0);
    return rc>=0?p:nullptr;
}
extern "C" __declspec(dllexport) int SaveToolImportMount(const char* image){
    if(!working(image)||mountedImage[0])return -11002;
    // FsInternalForVsh imports these from libkernel. Retail application
    // libkernel may omit them even though the VSH module itself loads and its
    // entry points resolve. Do not enter an unresolved import thunk.
    // An _fstatfs substitute is not sufficient: this module calls statfs/nmount.
    bool compatible=true;
    const char* dependencies[]={"statfs","nmount"};
    for(const char* name:dependencies){
        void* symbol=nullptr;int result=kernelSymbol(name,&symbol);
        trace("mount-dependency",name,0,result,symbol?1:0);
        if(result<0||!symbol)compatible=false;
    }
    if(!compatible){trace("mount-runtime-unavailable",nullptr,0,-11010);return -11010;}
    if(initIoctl()<0)return -11001;
    auto init=reinterpret_cast<int(*)(MountOptions*)>(fsSymbol("sceFsInitMountSaveDataOpt"));
    auto mount=reinterpret_cast<int(*)(MountOptions*,const char*,const char*,uint8_t*)>(fsSymbol("sceFsMountSaveData"));
    if(!init||!mount||!fsSymbol("sceFsInitUmountSaveDataOpt")||!fsSymbol("sceFsUmountSaveData"))return -11003;
    // Garlic uses heap storage for this ioctl: keep kernel output off the
    // Unity worker stack, with spare space beyond the documented 132-byte ABI.
    struct Key {uint8_t sealed[96],key[32];uint32_t result;};
    static_assert(sizeof(Key)==132,"sealed key ioctl ABI");
    const size_t keyCapacity=4096;
    Key* key=(Key*)calloc(1,keyCapacity);
    if(!key){trace("key-alloc",nullptr,0,-11009);return -11009;}
    auto releaseKey=[&](){volatile uint8_t* p=(volatile uint8_t*)key;for(size_t i=0;i<keyCapacity;i++)p[i]=0;free(key);};
    trace("key-open-begin",nullptr,0,0);
    int fd=sceKernelOpen(image,O_RDONLY,0);trace("key-open",nullptr,0,fd);if(fd<0){releaseKey();return fd;}
    trace("key-read-begin",nullptr,0,0);
    auto n=sceKernelPread(fd,key->sealed,96,0x800);trace("key-read",nullptr,0,(int)n);sceKernelClose(fd);
    if(n!=96||memcmp(key->sealed,"pfsSKKey",8)){releaseKey();return -11004;}
    trace("key-device-begin","/dev/pfsmgr",0,0);
    fd=sceKernelOpen("/dev/pfsmgr",O_RDWR,0);trace("key-device","/dev/pfsmgr",0,fd);
    if(fd>=0){
        trace("key-ioctl-begin","/dev/pfsmgr",0xc0845302,0);
        int rc=ioctlCall(fd,0xc0845302,key);trace("key-ioctl","/dev/pfsmgr",0xc0845302,rc,key->result);
        sceKernelClose(fd);if(rc<0||key->result)memset(key->key,0,32);
    }
    MountOptions options={};trace("mount-init-begin",nullptr,0,0);
    int rc=init(&options);trace("mount-init",nullptr,0,rc);if(rc<0){releaseKey();return rc;}options.budget="system";
    trace("mount-begin",mountPoint,0,0);
    rc=mount(&options,image,mountPoint,key->key);trace("mount",mountPoint,0,rc);
    if(rc<0){memset(key->key,0,32);trace("mount-zero-key-begin",mountPoint,0,0);rc=mount(&options,image,mountPoint,key->key);trace("mount-zero-key",mountPoint,0,rc);}
    releaseKey();
    if(rc<0)return rc;mountHandle=rc;strcpy(mountedImage,image);return 0;
}
extern "C" __declspec(dllexport) int SaveToolImportUnmount(){
    if(!mountedImage[0])return 0;
    auto init=reinterpret_cast<int(*)(UnmountOptions*)>(fsSymbol("sceFsInitUmountSaveDataOpt"));
    auto unmount=reinterpret_cast<int(*)(UnmountOptions*,const char*,int,int)>(fsSymbol("sceFsUmountSaveData"));
    if(!init||!unmount)return -11003;UnmountOptions options={};int rc=init(&options);if(rc<0)return rc;
    rc=unmount(&options,mountPoint,mountHandle,0);trace("unmount",mountPoint,0,rc);
    if(rc>=0){mountedImage[0]=0;mountHandle=-1;}return rc;
}
struct BlobRequest {const char* path;void* data;uint32_t size,padding;uint64_t* result;};
static_assert(sizeof(BlobRequest)==32,"PS5PARAM request ABI");
static int blobIo(const char* image,uint8_t* blob,bool write){
    if(!working(image)||mountedImage[0]||initIoctl()<0)return -11005;
    const char* devices[]={"/dev/pfsctldev","/dev/pfsctl","/dev/pfsmgr","/dev/devpfs.ctl","/dev/pfs"};
    bool empty=false,attempted=false;int last=-11006;
    for(auto device:devices){
        int fd=sceKernelOpen(device,O_RDONLY,0);if(fd<0)fd=sceKernelOpen(device,O_RDWR,0);if(fd<0){trace("open",device,0,fd);if(!attempted)last=fd;continue;}
        for(int i=0;i<2;i++){
            // Newer commands return an unsigned 64-bit output value, not a status code.
            // Acceptance is the ioctl return followed by magic/bounds and read-back checks.
            uint64_t result=0;BlobRequest request={image,blob,0x8000,0,&result};
            if(!write)memset(blob,0,0x8000);
            unsigned command=write?(i?0x80209118:0x80189112):(i?0xc0209116:0xc0189111);
            int rc=ioctlCall(fd,command,&request);int error=rc==-1?nativeErrno():0;trace(write?"write":"read",device,command,rc,result);attempted=true;
            if(rc>=0){if(write||!memcmp(blob,"PS5PARAM",8)){sceKernelClose(fd);return 1;}empty=true;}
            else if(last==-11006||last<-4095||(error!=25&&error!=45&&error!=95))last=rc==-1&&error?-error:rc;
        }sceKernelClose(fd);
    }
    return !write&&empty?0:last;
}
extern "C" __declspec(dllexport) int SaveToolImportReadMetadata(const char* image,uint8_t* output,int capacity){
    if(working(image)&&!diagnosticStarted){int fd=sceKernelOpen("/data/SaveToolManager/import-native.log",O_WRONLY|O_CREAT|O_TRUNC,0666);if(fd>=0)sceKernelClose(fd);diagnosticStarted=true;}
    if(!output||capacity<20)return -11007;uint8_t blob[0x8000];int rc=blobIo(image,blob,false);if(rc<=0){trace("metadata",nullptr,0,rc);return rc;}
    uint32_t version,size,offset;memcpy(&version,blob+8,4);memcpy(&size,blob+12,4);memcpy(&offset,blob+16,4);
    if(version||size<20||size>(uint32_t)capacity||offset<20||offset>sizeof(blob)||size>sizeof(blob)-offset||memcmp(blob+offset,"\0PSF",4))return -11007;
    memcpy(output,blob+offset,size);return (int)size;
}
extern "C" __declspec(dllexport) int SaveToolImportWriteMetadata(const char* image,const uint8_t* input,int size){
    if(!input||size<20||size>0x8000-20||memcmp(input,"\0PSF",4))return -11007;
    uint8_t blob[0x8000]={};memcpy(blob,"PS5PARAM",8);uint32_t off=20;memcpy(blob+12,&size,4);memcpy(blob+16,&off,4);memcpy(blob+20,input,size);
    int rc=blobIo(image,blob,true);if(rc<0)return rc;
    uint8_t check[0x8000];rc=SaveToolImportReadMetadata(image,check,sizeof(check));
    return rc==size&&!memcmp(check,input,size)?0:-11008;
}
