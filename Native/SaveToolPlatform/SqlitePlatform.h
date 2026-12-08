// SDK omits these optional POSIX declarations. This private SQLite build is
// read-only and uses absolute paths; no temporary files or owner changes.
#include <sys/types.h>
#include <sys/stat.h>
#include <unistd.h>
#include <errno.h>
#include <stddef.h>
static int spectrum_access(const char* p,int mode){struct stat s;if(stat(p,&s)<0)return -1;if(mode&2){errno=EACCES;return -1;}return 0;}
static char* spectrum_getcwd(char* p,size_t n){if(!p || n<2){errno=ERANGE;return NULL;}p[0]='/';p[1]=0;return p;}
static int spectrum_fchown(int fd,uid_t u,gid_t g){(void)fd;(void)u;(void)g;errno=EPERM;return -1;}
static uid_t spectrum_geteuid(void){return 1;}
static ssize_t spectrum_readlink(const char* p,char* b,size_t n){(void)p;(void)b;(void)n;errno=EINVAL;return -1;}
static char* spectrum_getenv(const char* n){(void)n;return NULL;}
static long spectrum_sysconf(int n){(void)n;return 16384;}
#define access spectrum_access
#define getcwd spectrum_getcwd
#define fchown spectrum_fchown
#define geteuid spectrum_geteuid
#define readlink spectrum_readlink
#define getenv spectrum_getenv
#define sysconf spectrum_sysconf

// Fixed system activity database path; no symlink discovery in this reader.
#define lstat stat
