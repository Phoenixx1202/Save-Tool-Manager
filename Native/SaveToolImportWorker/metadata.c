#include "protocol.h"
#include <string.h>
#include <stdlib.h>
// Reconstruct the only allowed changes from indexed SFO fields. Never accept
// arbitrary bytes from the UI as a writable file or a filesystem path.
int stm_patch_allowed(const unsigned char* a,const unsigned char* b,size_t n,int user,uint64_t account){
    if(!a||!b||n<20||n>STM_LIMIT||memcmp(a,"\0PSF",4)||user<=0||user==255||!account)return 0;
    uint32_t keys=stm_u32(a+8),data=stm_u32(a+12),count=stm_u32(a+16);
    if(count>512||keys<20+count*16||keys>=data||data>n)return 0;
    unsigned char* expected=malloc(n);if(!expected)return 0;memcpy(expected,a,n);
    uint32_t begins[512],ends[512],keyOffsets[512];int hasAccount=0,hasUser=0,ok=1;
    for(uint32_t i=0;i<count&&ok;i++){
        const unsigned char* e=a+20+i*16;
        uint32_t ko=(uint32_t)e[0]|(uint32_t)e[1]<<8,size=stm_u32(e+4),cap=stm_u32(e+8),off=stm_u32(e+12);
        if(ko>=data-keys||size>cap||off>n-data||cap>n-data-off){ok=0;break;}
        const char* key=(const char*)a+keys+ko;const char* end=memchr(key,0,data-keys-ko);
        if(!end||end-key>128){ok=0;break;}
        begins[i]=data+off;ends[i]=data+off+cap;keyOffsets[i]=keys+ko;
        for(uint32_t j=0;j<i;j++)if((begins[i]<ends[j]&&ends[i]>begins[j])||!strcmp(key,(const char*)a+keyOffsets[j]))ok=0;
        if(!strcmp(key,"ACCOUNT_ID")){
            if(size!=8){ok=0;break;}hasAccount=1;
            for(int k=0;k<8;k++)expected[data+off+k]=(unsigned char)(account>>(k*8));
        }else if(!strcmp(key,"USER_ID")){
            if(size!=4){ok=0;break;}hasUser=1;stm_put32(expected+data+off,(uint32_t)user);
        }else if(!strcmp(key,"PARAMS")){
            if(size<8){ok=0;break;}hasUser=1;stm_put32(expected+data+off+4,(uint32_t)user);
        }
    }
    ok=ok&&hasAccount&&hasUser&&!memcmp(expected,b,n);memset(expected,0,n);free(expected);return ok;
}
