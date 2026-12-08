#pragma once
#include "protocol.h"
void stm_log(const char* stage,int code);
int stm_backend_init(void);
int stm_identity(int user,unsigned char* output);
int stm_begin(const char* job,int user,unsigned char* sfo);
int stm_commit(const unsigned char* sfo,size_t length,int user);
int stm_abort(void);
int stm_unsafe(void);
