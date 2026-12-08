// SPDX-License-Identifier: GPL-3.0-or-later
// Included only by backend.c. All mutations are inside its private PS4 mount.
#include <dirent.h>
#define APOLLO_MAX_BYTES (512ULL*1024*1024)
static int apollo_path(char* out,size_t cap,const char* dir,const char* name){
    int n=snprintf(out,cap,"%s/%s",dir,name);return n>0&&(size_t)n<cap;
}
static int apollo_scan(const char* path,int depth,int source,int* count,uint64_t* bytes){
    char resolved[1024];struct stat st;
    if(depth>16||!realpath(path,resolved)||strcmp(path,resolved)||lstat(path,&st)<0||!S_ISDIR(st.st_mode))return -1;
    DIR* dir=opendir(path);if(!dir)return -1;struct dirent* ent;int ok=1;
    while((ent=readdir(dir))){
        const char* name=ent->d_name;if(!strcmp(name,".")||!strcmp(name,".."))continue;
        if(depth==0&&!strcmp(name,"sce_sys")){if(source)ok=0;if(!ok)break;continue;}
        char child[1024];if(++*count>4096||!apollo_path(child,sizeof(child),path,name)||lstat(child,&st)<0){ok=0;break;}
        if(S_ISDIR(st.st_mode)){if(apollo_scan(child,depth+1,source,count,bytes)<0){ok=0;break;}}
        else if(!S_ISREG(st.st_mode)||st.st_nlink!=1||st.st_size<0||(uint64_t)st.st_size>APOLLO_MAX_BYTES||(*bytes+=(uint64_t)st.st_size)>APOLLO_MAX_BYTES){ok=0;break;}
    }
    closedir(dir);return ok?0:-1;
}
static int apollo_clear(const char* path,int depth,int user){
    DIR* dir=opendir(path);if(!dir)return -1;struct dirent* ent;int ok=1;
    while((ent=readdir(dir))){
        const char* name=ent->d_name;if(!strcmp(name,".")||!strcmp(name,"..")||(depth==0&&!strcmp(name,"sce_sys")))continue;
        char child[1024];struct stat st;
        if(!user_matches(user)||!apollo_path(child,sizeof(child),path,name)||lstat(child,&st)<0){ok=0;break;}
        if(S_ISDIR(st.st_mode)){if(depth>=16||apollo_clear(child,depth+1,user)<0||rmdir(child)<0){ok=0;break;}}
        else if(!regular(child)||unlink(child)<0){ok=0;break;}
    }
    closedir(dir);return ok?0:-1;
}
static int apollo_copy_file(const char* source,const char* target,int user){
    struct stat original,parent,after;int exists=lstat(target,&original)==0;
    if(exists&&(!S_ISREG(original.st_mode)||original.st_nlink!=1))return -1;
    if(!exists&&errno!=ENOENT)return -1;
    char folder[1024];if(strlen(target)>=sizeof(folder))return -1;strcpy(folder,target);
    char* slash=strrchr(folder,'/');if(!slash)return -1;*slash=0;
    if(lstat(folder,&parent)<0||!S_ISDIR(parent.st_mode))return -1;
    if(exists){stm_log("apollo-local-file-mode",(int)(original.st_mode&0777));stm_log("apollo-local-file-uid",(int)original.st_uid);}
    int in=open(source,O_RDONLY|O_NOFOLLOW);if(in<0)return -1;
    // Preserve the local inode, owner, group and mode. Root-only replacement
    // files can pass worker readback while being inaccessible to the game.
    int out=open(target,O_WRONLY|O_NOFOLLOW|(exists?O_TRUNC:(O_CREAT|O_EXCL)),0600);if(out<0){close(in);return -1;}
    if(!exists){
        if(fchown(out,parent.st_uid,parent.st_gid)<0||fchmod(out,parent.st_mode&0666)<0){close(in);close(out);return -1;}
        if(fstat(out,&original)<0){close(in);close(out);return -1;}
    }
    unsigned char* data=malloc(65536);unsigned char* check=malloc(65536);int ok=data&&check;uint64_t done=0;ssize_t n;
    while(ok){
        n=read(in,data,65536);if(n<0&&errno==EINTR)continue;if(n==0)break;
        if(n<0||!user_matches(user)||(done+=(uint64_t)n)>APOLLO_MAX_BYTES){ok=0;break;}
        ssize_t at=0;while(at<n){ssize_t w=write(out,data+at,(size_t)(n-at));if(w<0&&errno==EINTR)continue;if(w<=0){ok=0;break;}at+=w;}
    }
    if(fstat(out,&after)<0||after.st_uid!=original.st_uid||after.st_gid!=original.st_gid||
       (after.st_mode&0777)!=(original.st_mode&0777)||after.st_ino!=original.st_ino)ok=0;
    if(fsync(out)<0)ok=0;
    if(close(out)<0)ok=0;
    // Compare every copied byte before allowing a successful commit.
    out=open(target,O_RDONLY|O_NOFOLLOW);if(out<0||lseek(in,0,SEEK_SET)<0)ok=0;
    while(ok){
        n=read(in,data,65536);if(n<0&&errno==EINTR)continue;if(n<0||!user_matches(user)){ok=0;break;}
        size_t got=0;while(got<(size_t)n){ssize_t r=read(out,check+got,(size_t)n-got);if(r<0&&errno==EINTR)continue;if(r<=0){ok=0;break;}got+=(size_t)r;}
        if(!ok||memcmp(data,check,(size_t)n)){ok=0;break;}
        if(n==0){unsigned char extra;if(read(out,&extra,1)!=0)ok=0;break;}
    }
    if(out>=0)close(out);
    close(in);free(data);free(check);return ok?0:-1;
}
static int apollo_copy_tree(const char* source,const char* target,int depth,int user){
    DIR* dir=opendir(source);if(!dir)return -1;struct dirent* ent;int ok=1;
    while((ent=readdir(dir))){
        const char* name=ent->d_name;if(!strcmp(name,".")||!strcmp(name,".."))continue;
        char from[1024],to[1024];struct stat st;
        if(!user_matches(user)||!apollo_path(from,sizeof(from),source,name)||!apollo_path(to,sizeof(to),target,name)||lstat(from,&st)<0){ok=0;break;}
        if(S_ISDIR(st.st_mode)){
            struct stat local,parent;
            if(lstat(to,&local)<0){
                if(errno!=ENOENT||lstat(target,&parent)<0||!S_ISDIR(parent.st_mode)||mkdir(to,0700)<0||
                   chown(to,parent.st_uid,parent.st_gid)<0||chmod(to,parent.st_mode&0777)<0){ok=0;break;}
            }else if(!S_ISDIR(local.st_mode)){ok=0;break;}
            if(depth>=16||apollo_copy_tree(from,to,depth+1,user)<0){ok=0;break;}
        }
        else if(!regular(from)||apollo_copy_file(from,to,user)<0){ok=0;break;}
    }
    closedir(dir);return ok?0:-1;
}
static int apollo_prune(const char* source,const char* target,int depth,int user){
    DIR* dir=opendir(target);if(!dir)return -1;struct dirent* ent;int ok=1;
    while((ent=readdir(dir))){
        const char* name=ent->d_name;if(!strcmp(name,".")||!strcmp(name,"..")||(depth==0&&!strcmp(name,"sce_sys")))continue;
        char from[1024],to[1024];struct stat a,b;
        if(!user_matches(user)||!apollo_path(from,sizeof(from),source,name)||!apollo_path(to,sizeof(to),target,name)||lstat(to,&b)<0){ok=0;break;}
        if(lstat(from,&a)<0){
            if(errno!=ENOENT){ok=0;break;}
            if(S_ISDIR(b.st_mode)){if(depth>=16||apollo_clear(to,depth+1,user)<0||rmdir(to)<0){ok=0;break;}}
            else if(!regular(to)||unlink(to)<0){ok=0;break;}
        }else if(S_ISDIR(b.st_mode)){
            if(!S_ISDIR(a.st_mode)||depth>=16||apollo_prune(from,to,depth+1,user)<0){ok=0;break;}
        }
    }
    closedir(dir);return ok?0:-1;
}
static int apollo_apply(int user){
    char source[220];struct stat st;snprintf(source,sizeof(source),"%s/apollo",directory);
    if(lstat(source,&st)<0)return errno==ENOENT?0:-12014;
    int count=0;uint64_t bytes=0;
    if(!ps4||apollo_scan(source,0,1,&count,&bytes)<0||count==0)return -12014;
    count=0;bytes=0;if(apollo_scan(point,0,0,&count,&bytes)<0)return -12014;
    stm_log("apollo-copy-begin",0);
    if(apollo_copy_tree(source,point,0,user)<0||apollo_prune(source,point,0,user)<0)return -12015;
    sync();stm_log("apollo-permissions-preserved",0);stm_log("apollo-copy-verified",0);return 0;
}
