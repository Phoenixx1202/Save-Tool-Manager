#include "SqlitePrefix.h"
#include "third_party/sqlite/sqlite3.h"
#include <stdlib.h>
#include <stdint.h>
#include <time.h>
#ifdef _WIN32
#define API __declspec(dllexport)
#else
#define API __attribute__((visibility("default")))
#endif
typedef struct {sqlite3* db;sqlite3_stmt* stmt;int user;time_t deadline;} Activity;
static int timeout(void* p){return time(NULL)>((Activity*)p)->deadline;}
API void SaveToolActivityClose(intptr_t handle){
    Activity* a=(Activity*)handle;if(!a)return;
    if(a->stmt)sqlite3_finalize(a->stmt);if(a->db)sqlite3_close(a->db);free(a);
}
API int SaveToolActivityOpen(const char* path,int user,intptr_t* handle){
    *handle=0;if(user<0)return SQLITE_MISUSE;
    Activity* a=(Activity*)calloc(1,sizeof(Activity));if(!a)return SQLITE_NOMEM;
    a->user=user;a->deadline=time(NULL)+10;
    int rc=sqlite3_open_v2(path,&a->db,SQLITE_OPEN_READONLY|SQLITE_OPEN_NOMUTEX,NULL);
    if(rc==SQLITE_OK){
        sqlite3_busy_timeout(a->db,750);
        sqlite3_progress_handler(a->db,1000,timeout,a);
        sqlite3_limit(a->db,SQLITE_LIMIT_LENGTH,1024*1024);
        rc=sqlite3_exec(a->db,"PRAGMA query_only=ON; PRAGMA cache_size=-2048; PRAGMA mmap_size=0;",NULL,NULL,NULL);
    }
    if(rc==SQLITE_OK)rc=sqlite3_prepare_v2(a->db,
        "SELECT log,user_id0,user_id1,user_id2,user_id3 FROM tbl_log WHERE event_id='ApplicationSessionEndBi' AND ?1 IN (user_id0,user_id1,user_id2,user_id3)",-1,&a->stmt,NULL);
    if(rc==SQLITE_OK)rc=sqlite3_bind_int(a->stmt,1,user);
    if(rc!=SQLITE_OK){SaveToolActivityClose((intptr_t)a);return rc;}
    *handle=(intptr_t)a;return SQLITE_OK;
}
API int SaveToolActivityNext(intptr_t handle,intptr_t* json,int* slot,int* participants){
    Activity* a=(Activity*)handle;if(!a)return -SQLITE_MISUSE;
    int rc=sqlite3_step(a->stmt);if(rc==SQLITE_DONE)return 0;if(rc!=SQLITE_ROW)return -rc;
    *slot=-1;*participants=0;
    for(int i=0;i<4;i++){int id=sqlite3_column_int(a->stmt,i+1);if(id>0 && id!=255)(*participants)++;if(id==a->user)*slot=i;}
    *json=(intptr_t)sqlite3_column_text(a->stmt,0);return 1;
}
