#pragma once
#include <stdint.h>
int SaveToolResolveService(uint32_t id,const char* path,const char* symbol,void** address);
void SaveToolServiceTrace(const char* stage,const char* symbol,int result);
