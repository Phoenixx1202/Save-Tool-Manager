#pragma once
#include <stdint.h>
#include <stddef.h>
#define STM_MAGIC 0x574d5453u
#define STM_VERSION 1u
#ifndef STM_PORT
#define STM_PORT 9237
#endif
#define STM_LIMIT 32768u
#ifndef STM_ROOT
#define STM_ROOT "/data/SaveToolManager"
#endif
enum { STM_HELLO=1, STM_READY=2, STM_PATCH=3, STM_ABORT=4, STM_DONE=5,
       STM_ERROR=6, STM_ABORTED=7, STM_ACCEPT=8, STM_IDENTITY_HELLO=9, STM_IDENTITY=10 };
static inline uint32_t stm_u32(const unsigned char* p){return (uint32_t)p[0]|(uint32_t)p[1]<<8|(uint32_t)p[2]<<16|(uint32_t)p[3]<<24;}
static inline uint64_t stm_u64(const unsigned char* p){return (uint64_t)stm_u32(p)|(uint64_t)stm_u32(p+4)<<32;}
static inline void stm_put32(unsigned char* p,uint32_t v){for(int i=0;i<4;i++)p[i]=(unsigned char)(v>>(i*8));}
static inline int stm_job(const unsigned char* p){for(int i=0;i<32;i++)if(!((p[i]>='0'&&p[i]<='9')||(p[i]>='a'&&p[i]<='f')))return 0;return 1;}
int stm_patch_allowed(const unsigned char* original,const unsigned char* patch,size_t length,int user,uint64_t account);
