// SPDX-License-Identifier: GPL-3.0-or-later
// PS4 PFS creation ABI/sequence: earthonion/garlic-worker src/ps5/savedata.c.
// All paths are derived from the authenticated job's private directory.
typedef struct { int blockSize;unsigned char flags[2]; } CreateOpt;
_Static_assert(sizeof(CreateOpt)==8,"PS4 PFS creation options ABI");
int sceFsInitCreatePfsSaveDataOpt(CreateOpt*);
int sceFsUfsAllocateSaveData(int,uint64_t,uint64_t,int);
int sceFsCreatePfsSaveDataImage(CreateOpt*,const char*,int,uint64_t,unsigned char*);
static int creating=0;

static const unsigned char* create_field(const unsigned char* sfo,size_t n,const char* key,uint32_t* length){
    if(n<20||memcmp(sfo,"\0PSF",4))return NULL;
    uint32_t keys=stm_u32(sfo+8),data=stm_u32(sfo+12),count=stm_u32(sfo+16);
    if(count>512||keys<20+16*count||keys>=data||data>n)return NULL;
    for(uint32_t i=0;i<count;i++){
        const unsigned char* e=sfo+20+i*16;uint32_t ko=e[0]|(uint32_t)e[1]<<8,off=stm_u32(e+12),len=stm_u32(e+4),cap=stm_u32(e+8);
        if(ko>=data-keys||len>cap||off>n-data||cap>n-data-off||!memchr(sfo+keys+ko,0,data-keys-ko))return NULL;
        if(!strcmp((const char*)sfo+keys+ko,key)){*length=len;return sfo+data+off;}
    }return NULL;
}
static int create_exact(const char* path,unsigned char* out,size_t bytes){
    int fd=open(path,O_RDONLY|O_NOFOLLOW);if(fd<0)return -1;struct stat st;
    int ok=fstat(fd,&st)==0&&S_ISREG(st.st_mode)&&st.st_nlink==1&&st.st_size==(off_t)bytes;
    size_t at=0;while(ok&&at<bytes){ssize_t n=read(fd,out+at,bytes-at);if(n<0&&errno==EINTR)continue;if(n<=0){ok=0;break;}at+=(size_t)n;}
    close(fd);return ok?0:-1;
}
static int create_write(const char* path,const unsigned char* data,size_t bytes){
    int fd=open(path,O_WRONLY|O_CREAT|O_EXCL|O_NOFOLLOW,0600);if(fd<0)return -1;
    size_t at=0;int ok=1;while(at<bytes){ssize_t n=write(fd,data+at,bytes-at);if(n<0&&errno==EINTR)continue;if(n<=0){ok=0;break;}at+=(size_t)n;}
    if(fchmod(fd,0666)<0||fsync(fd)<0)ok=0;
    if(close(fd)<0)ok=0;
    unsigned char* check=malloc(bytes?bytes:1);if(!check)return -1;
    if(create_exact(path,check,bytes)<0||memcmp(check,data,bytes))ok=0;
    memset(check,0,bytes);free(check);return ok?0:-1;
}
static int create_seed_file(const char* name,size_t limit,int required){
    char source[256],target[256];struct stat st;
    snprintf(source,sizeof(source),"%s/apollo-meta/%s",directory,name);
    if(lstat(source,&st)<0)return errno==ENOENT&&!required?0:-1;
    if(!S_ISREG(st.st_mode)||st.st_nlink!=1||st.st_size<1||(uint64_t)st.st_size>limit)return -1;
    unsigned char* data=malloc((size_t)st.st_size);if(!data)return -1;
    int ok=create_exact(source,data,(size_t)st.st_size)==0;
    if(!strcmp(name,"keystone")&&(st.st_size!=96||memcmp(data,"keystone",8)))ok=0;
    snprintf(target,sizeof(target),"%s/sce_sys/%s",point,name);
    if(ok&&create_write(target,data,(size_t)st.st_size)<0)ok=0;
    free(data);return ok?0:-1;
}
static int create_seed_metadata(void){
    char path[256];struct stat st;
    snprintf(path,sizeof(path),"%s/sce_sys",point);
    if(chmod(point,0777)<0)return -1;
    if(mkdir(path,0777)<0&&(errno!=EEXIST||lstat(path,&st)<0||!S_ISDIR(st.st_mode)))return -1;
    if(chmod(path,0777)<0||create_seed_file("param.sfo",STM_LIMIT,1)<0||create_seed_file("keystone",96,1)<0||
       create_seed_file("icon0.png",2*1024*1024,0)<0||create_seed_file("sce_icon0png1",2*1024*1024,0)<0)return -1;
    stm_log("create-metadata-ready",0);return 0;
}
static int create_ps4(int user){
    char path[256],resolved[1024];unsigned char request[16],stone[96];struct stat st;
    creating=0;snprintf(path,sizeof(path),"%s/create-ps4.bin",directory);
    if(lstat(path,&st)<0)return errno==ENOENT?0:-12016;
    if(create_exact(path,request,sizeof(request))<0||memcmp(request,"STMC",4)||stm_u32(request+4)!=1)return -12016;
    uint64_t bytes=stm_u64(request+8);if(bytes<32768||bytes>1024ULL*1024*1024||bytes%32768)return -12016;
    if(lstat(image,&st)==0||errno!=ENOENT)return -12016;
    if(lstat(keyPath,&st)==0||errno!=ENOENT)return -12016;
    snprintf(path,sizeof(path),"%s/apollo-meta",directory);
    if(!realpath(path,resolved)||strcmp(path,resolved)||lstat(path,&st)<0||!S_ISDIR(st.st_mode))return -12016;
    snprintf(path,sizeof(path),"%s/apollo-meta/keystone",directory);
    if(create_exact(path,stone,sizeof(stone))<0||memcmp(stone,"keystone",8))return -12016;
    snprintf(path,sizeof(path),"%s/apollo-meta/param.sfo",directory);
    int n=read_file(path,verify,STM_LIMIT);uint32_t len=0;
    if(n<20)return -12016;
    const unsigned char* account=create_field(verify,(size_t)n,"ACCOUNT_ID",&len);
    if(!account||len!=8||!stm_patch_allowed(verify,verify,(size_t)n,user,stm_u64(account)))return -12016;
    const unsigned char* blocks=create_field(verify,(size_t)n,"SAVEDATA_BLOCKS",&len);
    if(!blocks||len!=8||stm_u64(blocks)!=bytes/32768)return -12016;
    const unsigned char* title=create_field(verify,(size_t)n,"TITLE_ID",&len);
    if(!title||len!=10||memcmp(title,"CUSA",4)||title[9])return -12016;
    for(int i=4;i<9;i++)if(title[i]<'0'||title[i]>'9')return -12016;
    if(!user_matches(user))return -12007;
    // Heap buffer and explicit status checks, including key magic. Never fall
    // back to a zero key or reuse a foreign console's sealed key.
    unsigned char* keys=calloc(1,4096);if(!keys)return -12017;
    int rc=-12017,fd=open("/dev/pfsmgr",O_RDWR);
    if(fd<0)goto done;
    int result=ioctl(fd,0x40845303,keys);close(fd);stm_log("create-key-generate",result);
    if(result<0||stm_u32(keys+128)||memcmp(keys,"pfsSKKey",8))goto done;
    memset(keys+96,0,4096-96);fd=open("/dev/pfsmgr",O_RDWR);if(fd<0)goto done;
    result=ioctl(fd,0xc0845302,keys);close(fd);stm_log("create-key-decrypt",result);
    if(result<0||stm_u32(keys+128))goto done;
    fd=open(image,O_RDWR|O_CREAT|O_EXCL|O_NOFOLLOW,0600);if(fd<0)goto done;
    result=sceFsUfsAllocateSaveData(fd,bytes,0,0);close(fd);stm_log("create-allocate",result);
    if(result<0)goto done;
    CreateOpt opt={0};result=sceFsInitCreatePfsSaveDataOpt(&opt);
    if(result<0)goto done;
    opt.blockSize=32768;
    result=sceFsCreatePfsSaveDataImage(&opt,image,0,bytes,keys+96);stm_log("create-format",result);
    if(result<0)goto done;
    fd=open(image,O_RDONLY|O_NOFOLLOW);if(fd<0)goto done;
    unsigned char header[64];int good=fstat(fd,&st)==0&&S_ISREG(st.st_mode)&&st.st_size==(off_t)bytes&&
        pread(fd,header,sizeof(header),0)==sizeof(header)&&stm_u64(header)==1&&stm_u32(header+32)==32768&&stm_u64(header+56)==bytes/32768;
    if(fsync(fd)<0)good=0;
    close(fd);if(!good||create_write(keyPath,keys,96)<0)goto done;
    creating=1;rc=0;stm_log("create-image-ready",0);
done:
    memset(keys,0,4096);free(keys);return rc;
}
