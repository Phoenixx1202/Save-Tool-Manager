#include <kernel.h>
#include <sys/stat.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <fcntl.h>
#include "StorageSpace.h"

// Resolve an exported wrapper; never issue a raw syscall from the application.
extern "C" __declspec(dllexport) int SaveToolReadOpenPsId(unsigned char* output,int capacity)
{
    if(!output||capacity<16)return -10001;
    memset(output,0,16);void* address=nullptr;
    if(sceKernelDlsym((SceKernelModule)0x2001,"sceKernelGetOpenPsId",&address)<0||!address){
        address=nullptr;sceKernelDlsym((SceKernelModule)0x1,"sceKernelGetOpenPsId",&address);
    }
    if(!address)return -10003;
    unsigned char value[256]={};int rc=reinterpret_cast<int(*)(void*)>(address)(value);
    if(rc==0)memcpy(output,value,16);memset(value,0,sizeof(value));return rc;
}

// Same mounted-volume check used by Spectrum. An empty /mnt/usbN is not a USB.
extern "C" __declspec(dllexport) int64_t SaveToolBackupVolume(int slot)
{
    char path[64];
    if(slot < -1 || slot > 7) return 0;
    if(slot==-1)snprintf(path,sizeof(path),"/data/SaveToolManager");
    else snprintf(path,sizeof(path),"/mnt/usb%d",slot);
    SceKernelStat volume={},parent={};
    if(sceKernelStat(path,&volume)!=0 || !S_ISDIR(volume.st_mode))return 0;
    if(slot>=0 && (sceKernelStat("/mnt",&parent)!=0 || parent.st_dev==volume.st_dev))return 0;
    return (int64_t)(((uint64_t)volume.st_dev<<32)|((uint64_t)volume.st_ino&0xffffffffu))|1;
}

extern "C" __declspec(dllexport) int64_t SaveToolBackupFreeBytes(int slot,int64_t identity)
{
    if(!identity || SaveToolBackupVolume(slot)!=identity)return -1;
    char path[64];
    if(slot==-1)snprintf(path,sizeof(path),"/data/SaveToolManager");
    else snprintf(path,sizeof(path),"/mnt/usb%d",slot);
    StorageSpace::Stats stats={};
    // Invoke the kernel's exported trampoline. A raw syscall instruction inside
    // an application PRX can terminate the process on PS5.
    // Same resolution/ABI as NextXploreNative's nxpGetStorageInfo.
    void* address=nullptr;
    if(sceKernelDlsym((SceKernelModule)0x2001,"_fstatfs",&address)<0 || !address){
        address=nullptr;sceKernelDlsym((SceKernelModule)0x1,"_fstatfs",&address);
    }
    if(!address)return -1; // Unsupported firmware: unknown space, never a raw fallback.
    int fd=sceKernelOpen(path,O_RDONLY,0);if(fd<0)return -1;
    int result=reinterpret_cast<int(*)(int,void*)>(address)(fd,&stats);
    sceKernelClose(fd);
    if(result!=0 || SaveToolBackupVolume(slot)!=identity)return -1;
    return StorageSpace::Available(stats);
}

// Same-filesystem rename preserves an existing slot until the complete verified
// image is ready. Never truncate or unlink the destination first.
extern "C" __declspec(dllexport) int SaveToolReplaceSave(const char* staged,const char* target)
{
    if(!staged||!target||strncmp(target,"/user/home/",11)||strstr(target,"/../")||strstr(target,"/./"))return -10001;
    // Trophy replacement is limited to one existing registered T2PD file.
    const bool trophy=strstr(target,"/trophy2/")!=nullptr;
    if(trophy){
        const char* p=target+11;
        for(int i=0;i<8;i++)if(!p[i]||!((p[i]>='0'&&p[i]<='9')||(p[i]>='a'&&p[i]<='f')))return -10001;
        p+=8;const char* prefix="/trophy2/nobackup/data/NPWR";
        if(strncmp(p,prefix,strlen(prefix)))return -10001;p+=strlen(prefix);
        for(int i=0;i<5;i++)if(p[i]<'0'||p[i]>'9')return -10001;p+=5;
        if(*p++!='_')return -10001;
        for(int i=0;i<2;i++)if(p[i]<'0'||p[i]>'9')return -10001;p+=2;
        if(strcmp(p,"/TRPTITLE.DAT"))return -10001;
    }else if(!strstr(target,"/savedata_prospero/")){
        // PS4 commits use the same single-file primitive, coordinated by the
        // managed pair journal. Only the active profile's CUSA directory is valid.
        const char* p=target+11;
        for(int i=0;i<8;i++)if(!p[i]||!((p[i]>='0'&&p[i]<='9')||(p[i]>='a'&&p[i]<='f')))return -10001;
        p+=8;if(strncmp(p,"/savedata/CUSA",14))return -10001;p+=14;
        for(int i=0;i<5;i++)if(p[i]<'0'||p[i]>'9')return -10001;
        p+=5;if(*p!='/'||!p[1]||strchr(p+1,'/'))return -10001;
    }
    const char* a=strrchr(staged,'/');const char* b=strrchr(target,'/');
    if(!a||!b||a-staged!=b-target||strncmp(staged,target,b-target)||strncmp(a+1,".stm-restore-",13))return -10001;
    SceKernelStat src={},dst={};
    int rc=sceKernelStat(staged,&src);if(rc<0)return rc;
    rc=sceKernelStat(target,&dst);if(rc<0)return rc;
    if(!S_ISREG(src.st_mode)||!S_ISREG(dst.st_mode)||src.st_size!=dst.st_size||src.st_dev!=dst.st_dev)return -10002;
    // Avoid changing ownership silently. Legacy-created images must have the same owner.
    if(src.st_uid!=dst.st_uid||src.st_gid!=dst.st_gid)return -10003;
    rc=sceKernelChmod(staged,dst.st_mode&0777);if(rc<0)return rc;
    rc=sceKernelRename(staged,target);if(rc<0)return rc;
    char directory[1024];size_t n=(size_t)(b-target);
    if(n>=sizeof(directory))return 1;
    memcpy(directory,target,n);directory[n]=0;
    int fd=sceKernelOpen(directory,O_RDONLY,0);if(fd<0)return 1;
    rc=sceKernelFsync(fd);sceKernelClose(fd);
    return rc<0?1:0; // Committed; a flush warning must never be reported as "unchanged".
}
