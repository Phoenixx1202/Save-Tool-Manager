// Separate VFS compatibility for the narrowly scoped save registration writer.
// Managed callers reject links and arbitrary paths before opening a system DB.
#include "SqlitePlatform.h"
#undef access
static int stm_index_access(const char* path,int mode){struct stat s;(void)mode;return stat(path,&s);}
#define access stm_index_access
