// SPDX-License-Identifier: GPL-3.0-or-later
// PS5 API sequence references: earthonion/garlic-worker and c0w-ar/ps5-sd-tool.
// Only Save Tool Manager's private copied image is ever mounted or modified.
#include "backend.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <fcntl.h>
#include <errno.h>
#include <signal.h>
#include <sys/stat.h>
#include <sys/ioctl.h>
#include <ps5/kernel.h>
typedef struct { unsigned char reserved;const char* budget; } MountOpt;
typedef struct { unsigned char reserved; } UnmountOpt;
int sceFsInitMountSaveDataOpt(MountOpt*);
int sceFsMountSaveData(MountOpt*,const char*,const char*,unsigned char*);
int sceFsInitUmountSaveDataOpt(UnmountOpt*);
int sceFsUmountSaveData(UnmountOpt*,const char*,int,int);
int sceUserServiceInitialize(void*);
int sceUserServiceGetForegroundUser(int*);
static char directory[160],image[180],point[180],lease[180],keyPath[180];
static int mounted=0,handle=-1,blobPresent=0,unsafe=0,ps4=0;
static unsigned char blob[STM_LIMIT],verify[STM_LIMIT];
void stm_log(const char* stage,int code){
    int fd=open(STM_ROOT "/import-worker.log",O_WRONLY|O_CREAT|O_APPEND|O_NOFOLLOW,0600);
    if(fd>=0){char line[160];int n=snprintf(line,sizeof(line),"[worker-v1] %s rc=%d hex=%08x errno=%d\n",stage,code,(unsigned)code,errno);if(n>0)write(fd,line,(size_t)n);close(fd);}
}
static int regular(const char* path){struct stat st;return lstat(path,&st)==0&&S_ISREG(st.st_mode)&&st.st_nlink==1;}
static int user_matches(int user){int current=-1;return sceUserServiceGetForegroundUser(&current)>=0&&current==user;}
int sceKernelGetOpenPsId(void*);
int stm_identity(int user,unsigned char* output){
    if(!output)return -12019;
    memset(output,0,16);if(!user_matches(user))return -12007;
    unsigned char value[256]={0};int rc=sceKernelGetOpenPsId(value);
    stm_log("identity-read",rc);unsigned any=0;for(int i=0;i<16;i++)any|=value[i];
    if(rc==0&&any&&user_matches(user))memcpy(output,value,16);else rc=-12019;
    volatile unsigned char* wipe=value;for(size_t i=0;i<sizeof(value);i++)wipe[i]=0;
    return rc;
}
static int read_file(const char* path,unsigned char* out,size_t cap){
    int fd=open(path,O_RDONLY|O_NOFOLLOW);if(fd<0)return -1;struct stat st;
    if(fstat(fd,&st)<0||!S_ISREG(st.st_mode)||st.st_size<20||(uint64_t)st.st_size>cap){close(fd);return -1;}
    size_t done=0,total=(size_t)st.st_size;
    while(done<total){ssize_t n=read(fd,out+done,total-done);if(n<0&&errno==EINTR)continue;if(n<=0){close(fd);return -1;}done+=(size_t)n;}
    close(fd);return (int)total;
}
int stm_backend_init(void){
    sceUserServiceInitialize(NULL);
    uint8_t caps[16],check[16];pid_t pid=getpid();
    if(kernel_set_ucred_authid(pid,0x4800000000000010ULL)<0||kernel_get_ucred_authid(pid)!=0x4800000000000010ULL)return -12011;
    if(kernel_get_ucred_caps(pid,caps)<0)return -12011;
    caps[7]|=0x40;
    if(kernel_set_ucred_caps(pid,caps)<0||kernel_get_ucred_caps(pid,check)<0||memcmp(caps,check,16))return -12011;
    if(getuid()!=0&&setuid(0)<0)return -12011;
    stm_log("privileges-ready",0);return 0;
}
static int blob_io(int writeMode){
    const char* devices[]={"/dev/pfsctldev","/dev/pfsctl","/dev/pfsmgr","/dev/devpfs.ctl","/dev/pfs"};
    int last=-1,soft=0;
    for(size_t d=0;d<5;d++){
        int fd=open(devices[d],O_RDONLY);if(fd<0)fd=open(devices[d],O_RDWR);if(fd<0)continue;
        for(int alt=0;alt<2;alt++){
            uint64_t result=0;
            struct {const char* path;void* data;uint32_t size,padding;uint64_t* result;} request={image,blob,STM_LIMIT,0,&result};
            _Static_assert(sizeof(request)==32,"PS5PARAM ABI");
            if(!writeMode)memset(blob,0,sizeof(blob));
            unsigned long cmd=writeMode?(alt?0x80209118:0x80189112):(alt?0xc0209116:0xc0189111);
            int rc=ioctl(fd,cmd,&request);stm_log(writeMode?"blob-write":"blob-read",rc);
            if(rc>=0){if(writeMode||!memcmp(blob,"PS5PARAM",8)){close(fd);return 1;}soft=1;}else last=-errno;
        }close(fd);
    }
    return !writeMode&&soft?0:last;
}
static int read_blob(unsigned char* out){
    int rc=blob_io(0);if(rc<=0)return rc;
    uint32_t size=stm_u32(blob+12),offset=stm_u32(blob+16);
    if(stm_u32(blob+8)||size<20||offset<20||offset>STM_LIMIT||size>STM_LIMIT-offset||memcmp(blob+offset,"\0PSF",4))return -12004;
    memcpy(out,blob+offset,size);return (int)size;
}
static int region_empty(void){
    int fd=open(image,O_RDONLY|O_NOFOLLOW);if(fd<0)return 0;
    ssize_t n=pread(fd,blob,sizeof(blob),0xc00);close(fd);if(n!=sizeof(blob))return 0;
    for(size_t i=0;i<sizeof(blob);i++)if(blob[i])return 0;
    return 1;
}
int stm_unsafe(void){return unsafe;}
int stm_abort(void){
    if(mounted){UnmountOpt opt={0};int rc=sceFsInitUmountSaveDataOpt(&opt);if(rc>=0)rc=sceFsUmountSaveData(&opt,point,handle,0);stm_log("unmount",rc);if(rc<0)return -12009;mounted=0;handle=-1;sync();}
    if(unsafe){if(unlink(lease)<0&&errno!=ENOENT)return -12009;unsafe=0;}
    if(point[0])rmdir(point);
    return 0;
}
#include "create_ps4.h"
int stm_begin(const char* job,int user,unsigned char* sfo){
    if(strlen(job)!=32||!stm_job((const unsigned char*)job)||!user_matches(user))return -12007;
    snprintf(directory,sizeof(directory),STM_ROOT "/import-work/%s",job);
    snprintf(image,sizeof(image),"%s/save.img",directory);snprintf(point,sizeof(point),"%s/mount",directory);snprintf(lease,sizeof(lease),"%s/mount.pending",directory);
    char resolved[1024];struct stat st;
    if(!realpath(directory,resolved)||strcmp(directory,resolved)||lstat(directory,&st)<0||!S_ISDIR(st.st_mode))return -12002;
    snprintf(keyPath,sizeof(keyPath),"%s/key.bin",directory);
    int creation=create_ps4(user);if(creation<0)return creation;
    if(!regular(image))return -12002;
    int fd=open(image,O_RDONLY|O_NOFOLLOW);if(fd<0)return -12003;
    unsigned char hdr[8];int valid=pread(fd,hdr,8,0)==8&&stm_u32(hdr+4)==0&&(stm_u32(hdr)==1||stm_u32(hdr)==2);close(fd);if(!valid)return -12003;
    ps4=stm_u32(hdr)==1;stm_log(ps4?"begin-ps4":"begin-ps5",0);
    // PS4 stores its sealed key beside the image and its SFO inside PFS.
    // It has no PS5PARAM header. Never run the PS5 blob ioctls against PFS v1.
    snprintf(keyPath,sizeof(keyPath),"%s/key.bin",directory);
    if(ps4&&(!regular(keyPath)||lstat(keyPath,&st)<0||st.st_size!=96))return -12003;
    int length=ps4?0:read_blob(sfo);blobPresent=length>0;
    if(!ps4&&length<=0&&!region_empty())return -12004;
    if(mkdir(point,0700)<0)return -12002;
    fd=open(lease,O_WRONLY|O_CREAT|O_EXCL|O_NOFOLLOW,0600);if(fd<0){rmdir(point);return -12002;}
    if(write(fd,"pending\n",8)!=8||fsync(fd)<0){close(fd);unlink(lease);rmdir(point);return -12002;}close(fd);unsafe=1;
    unsigned char* key=calloc(1,4096);if(!key){stm_abort();return -12003;}
    fd=open(ps4?keyPath:image,O_RDONLY|O_NOFOLLOW);int good=fd>=0&&pread(fd,key,96,ps4?0:0x800)==96&&!memcmp(key,"pfsSKKey",8);if(fd>=0)close(fd);
    if(!good){free(key);stm_abort();return -12003;}
    fd=open("/dev/pfsmgr",O_RDWR);int rc=-1;
    if(fd>=0){rc=ioctl(fd,0xc0845302,key);stm_log("key-ioctl",rc);close(fd);}
    stm_log("key-status",(int)stm_u32(key+128));
    if(ps4&&(rc<0||stm_u32(key+128))){memset(key,0,4096);free(key);stm_abort();return -12013;}
    if(rc<0||stm_u32(key+128))memset(key+96,0,32);
    MountOpt opt={0};rc=sceFsInitMountSaveDataOpt(&opt);opt.budget="system";
    if(rc>=0){
        stm_log("mount-begin",0);signal(SIGPIPE,SIG_DFL);rc=sceFsMountSaveData(&opt,image,point,key+96);signal(SIGPIPE,SIG_IGN);stm_log("mount",rc);
        if(rc<0&&!ps4){memset(key+96,0,32);signal(SIGPIPE,SIG_DFL);rc=sceFsMountSaveData(&opt,image,point,key+96);signal(SIGPIPE,SIG_IGN);stm_log("mount-zero",rc);}
    }
    volatile unsigned char* clear=key;for(int i=0;i<4096;i++)clear[i]=0;free(key);
    if(rc<0){stm_abort();return -12006;}mounted=1;handle=rc;
    if(!user_matches(user)){stm_abort();return -12007;}
    if(creating&&create_seed_metadata()<0){stm_abort();return -12018;}
    if(!blobPresent){char path[220];snprintf(path,sizeof(path),"%s/sce_sys/param.sfo",point);length=read_file(path,sfo,STM_LIMIT);}
    if(length<20||memcmp(sfo,"\0PSF",4)){stm_abort();return -12005;}
    return length;
}
#include "apollo.h"
int stm_commit(const unsigned char* sfo,size_t length,int user){
    if(!mounted||!user_matches(user))return -12007;
    int apollo=apollo_apply(user);if(apollo<0)return apollo;
    char path[220];snprintf(path,sizeof(path),"%s/sce_sys/param.sfo",point);
    // The image is a private copy. Never follow a malicious mounted metadata link.
    char resolved[1024];if(!realpath(path,resolved)||strcmp(path,resolved))return -12005;
    int fd=open(path,O_WRONLY|O_TRUNC|O_NOFOLLOW);if(fd<0)return -12008;
    size_t done=0;int ok=1;
    while(done<length){ssize_t n=write(fd,sfo+done,length-done);if(n<0&&errno==EINTR)continue;if(n<=0){ok=0;break;}done+=(size_t)n;}
    if(fsync(fd)<0)ok=0;
    if(close(fd)<0)ok=0;
    if(!ok||read_file(path,verify,STM_LIMIT)!=(int)length||memcmp(sfo,verify,length))return -12008;
    int rc=stm_abort();if(rc<0)return rc;
    if(blobPresent){
        if(length>STM_LIMIT-20)return -12005;
        memset(blob,0,sizeof(blob));memcpy(blob,"PS5PARAM",8);stm_put32(blob+12,(uint32_t)length);stm_put32(blob+16,20);memcpy(blob+20,sfo,length);
        if(blob_io(1)<0||read_blob(verify)!=(int)length||memcmp(sfo,verify,length))return -12008;
    }
    if(!user_matches(user))return -12007;
    stm_log("commit-verified",0);return 0;
}
