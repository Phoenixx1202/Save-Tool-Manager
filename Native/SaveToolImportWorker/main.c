// SPDX-License-Identifier: GPL-3.0-or-later
#include "backend.h"
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <unistd.h>
#include <signal.h>
#include <fcntl.h>
#include <errno.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/time.h>
#include <netinet/in.h>
#include <arpa/inet.h>
static int exact(int fd,void* data,size_t n,int writing){
    unsigned char* p=data;
    while(n){ssize_t got=writing?send(fd,p,n,0):recv(fd,p,n,0);if(got<0&&errno==EINTR)continue;if(got<=0)return -1;p+=got;n-=(size_t)got;}return 0;
}
static int send_frame(int fd,uint32_t op,const void* data,uint32_t n){
    unsigned char header[16];stm_put32(header,STM_MAGIC);stm_put32(header+4,STM_VERSION);stm_put32(header+8,op);stm_put32(header+12,n);
    return exact(fd,header,16,1)<0||exact(fd,(void*)data,n,1)<0?-1:0;
}
static int read_frame(int fd,uint32_t* op,unsigned char* data,uint32_t* n){
    unsigned char h[16];if(exact(fd,h,16,0)<0)return -1;
    if(stm_u32(h)!=STM_MAGIC||stm_u32(h+4)!=STM_VERSION||stm_u32(h+12)>STM_LIMIT)return -1;
    *op=stm_u32(h+8);*n=stm_u32(h+12);return exact(fd,data,*n,0);
}
static void fail(int fd,int code){
    int cleanup=stm_abort();if(cleanup<0)code=cleanup;
    unsigned char data[8];stm_put32(data,(uint32_t)code);stm_put32(data+4,(uint32_t)stm_unsafe());
    stm_log("request-failed",code);send_frame(fd,STM_ERROR,data,8);
}
static int same_token(const unsigned char* a,const unsigned char* b){unsigned diff=0;for(int i=0;i<32;i++)diff|=a[i]^b[i];return diff==0;}
int main(void){
    // One local job per process. No HTTP, remote jobs, telemetry or self-update.
    signal(SIGPIPE,SIG_IGN);
    int server=socket(AF_INET,SOCK_STREAM,0);if(server<0)return 1;
    int yes=1;setsockopt(server,SOL_SOCKET,SO_REUSEADDR,&yes,sizeof(yes));
    struct sockaddr_in address={0};address.sin_family=AF_INET;address.sin_port=htons(STM_PORT);address.sin_addr.s_addr=htonl(INADDR_LOOPBACK);
    if(bind(server,(struct sockaddr*)&address,sizeof(address))<0||listen(server,1)<0){close(server);return 2;}
    struct timeval timeout={20,0};setsockopt(server,SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof(timeout));
    unsigned char token[32];struct stat st;
    int file=open(STM_ROOT "/import-worker.token",O_RDONLY|O_NOFOLLOW);
    int valid=file>=0&&fstat(file,&st)==0&&S_ISREG(st.st_mode)&&st.st_size==32&&st.st_nlink==1&&read(file,token,32)==32;
    if(file>=0)close(file);
    if(!valid){close(server);return 3;}
    int logfd=open(STM_ROOT "/import-worker.log",O_WRONLY|O_CREAT|O_TRUNC|O_NOFOLLOW,0600);if(logfd>=0)close(logfd);
    int init=stm_backend_init();stm_log("ready",init);
    unsigned char *packet=malloc(STM_LIMIT),*original=malloc(STM_LIMIT);if(!packet||!original){free(packet);free(original);close(server);return 4;}
    // Limit unauthenticated connections, as well as time with no connection.
    for(int attempts=0;attempts<4;attempts++){
        struct sockaddr_in peer;socklen_t plen=sizeof(peer);int fd=accept(server,(struct sockaddr*)&peer,&plen);if(fd<0)break;
        timeout.tv_sec=120;setsockopt(fd,SOL_SOCKET,SO_RCVTIMEO,&timeout,sizeof(timeout));setsockopt(fd,SOL_SOCKET,SO_SNDTIMEO,&timeout,sizeof(timeout));
        uint32_t op=0,n=0;
        if(peer.sin_addr.s_addr!=htonl(INADDR_LOOPBACK)||read_frame(fd,&op,packet,&n)<0||(op!=STM_HELLO&&op!=STM_IDENTITY_HELLO)||n!=76||!same_token(token,packet)||!stm_job(packet+32)){close(fd);continue;}
        char job[33];memcpy(job,packet+32,32);job[32]=0;
        int user=(int)stm_u32(packet+64);uint64_t account=stm_u64(packet+68);
        if(user<=0||user==255||!account){fail(fd,-12007);close(fd);break;}
        if(send_frame(fd,STM_ACCEPT,packet,64)<0){close(fd);break;}
        if(init<0){fail(fd,init);close(fd);break;}
        if(op==STM_IDENTITY_HELLO){
            unsigned char id[16]={0};int rc=stm_identity(user,id);
            if(rc<0)fail(fd,rc);else send_frame(fd,STM_IDENTITY,id,sizeof(id));
            volatile unsigned char* wipe=id;for(size_t i=0;i<sizeof(id);i++)wipe[i]=0;
            close(server);server=-1;
            close(fd);break;
        }
        int length=stm_begin(job,user,original);
        if(length<0){fail(fd,length);close(fd);break;}
        if(send_frame(fd,STM_READY,original,(uint32_t)length)<0){stm_abort();close(fd);break;}
        if(read_frame(fd,&op,packet,&n)<0){stm_abort();close(fd);break;}
        if(op==STM_ABORT&&n==0){int rc=stm_abort();if(rc<0)fail(fd,rc);else send_frame(fd,STM_ABORTED,NULL,0);close(fd);break;}
        if(op!=STM_PATCH||n!=(uint32_t)length||!stm_patch_allowed(original,packet,n,user,account)){fail(fd,-12012);close(fd);break;}
        int rc=stm_commit(packet,n,user);
        if(rc<0)fail(fd,rc);else send_frame(fd,STM_DONE,packet,n);
        close(fd);break;
    }
    int rc=stm_abort();stm_log("exit",rc);memset(token,0,sizeof(token));free(packet);free(original);if(server>=0)close(server);return rc<0?5:0;
}
