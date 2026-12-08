#include "SaveIndexPrefix.h"
#include "third_party/sqlite/sqlite3.h"
#include <stdint.h>
#include <stdlib.h>
#ifndef _WIN32
#include <kernel.h>
#include <fcntl.h>
#endif
#define API __attribute__((visibility("default")))
API int SaveToolRecoverySync(const char* path){
#ifdef _WIN32
    (void)path;return 0;
#else
    int fd=sceKernelOpen(path,O_RDONLY,0);if(fd<0)return fd;
    int rc=sceKernelFsync(fd);sceKernelClose(fd);return rc;
#endif
}
// Dedicated SQLite instance, never the read-only activity reader's connection.
// No schema creation, row replacement or SQL supplied by manifests.
API int SaveToolSaveIndexFinish(intptr_t handle,int commit){
    sqlite3* db=(sqlite3*)handle;if(!db)return SQLITE_MISUSE;
    int rc=sqlite3_exec(db,commit?"COMMIT":"ROLLBACK",0,0,0);
    if(rc!=SQLITE_OK)sqlite3_exec(db,"ROLLBACK",0,0,0);
    sqlite3_close(db);return rc;
}
API int SaveToolSaveIndexBegin(const char* path,int user,const char* title,const char* directory,const char* game,
    const char* main,const char* sub,const char* detail,const char* time,
    int64_t blocks,int64_t systemBlocks,int64_t sizeKiB,int64_t account,int64_t listParam,intptr_t* handle){
    *handle=0;sqlite3* db=0;sqlite3_stmt* stmt=0;
    int rc=sqlite3_open_v2(path,&db,SQLITE_OPEN_READWRITE,0);
    if(rc!=SQLITE_OK){if(db)sqlite3_close(db);return rc;}
    sqlite3_busy_timeout(db,1500);
    rc=sqlite3_exec(db,"PRAGMA synchronous=FULL; BEGIN IMMEDIATE",0,0,0);
    if(rc==SQLITE_OK)rc=sqlite3_prepare_v2(db,"SELECT count(*) FROM savedata WHERE title_id=?1 AND dir_name=?2",-1,&stmt,0);
    if(rc==SQLITE_OK){
        sqlite3_bind_text(stmt,1,title,-1,SQLITE_TRANSIENT);sqlite3_bind_text(stmt,2,directory,-1,SQLITE_TRANSIENT);
        int step=sqlite3_step(stmt);rc=step==SQLITE_ROW?(sqlite3_column_int(stmt,0)==0?SQLITE_OK:SQLITE_CONSTRAINT):step;
    }
    if(stmt){sqlite3_finalize(stmt);stmt=0;}
    if(rc==SQLITE_OK)rc=sqlite3_prepare_v2(db,
        "INSERT INTO savedata (title_id,dir_name,main_title,sub_title,detail,is_broken,user_param,blocks,free_blocks,size_kib,mtime,fake_broken,account_id,user_id,faked_owner,cloud_revision,game_title_id,system_blocks) "
        "VALUES (?1,?2,?3,?4,?5,0,?6,?7,0,?8,?9,0,?10,?11,0,0,?12,?13)",-1,&stmt,0);
    if(rc==SQLITE_OK){
        sqlite3_bind_text(stmt,1,title,-1,SQLITE_TRANSIENT);sqlite3_bind_text(stmt,2,directory,-1,SQLITE_TRANSIENT);
        sqlite3_bind_text(stmt,3,main,-1,SQLITE_TRANSIENT);sqlite3_bind_text(stmt,4,sub,-1,SQLITE_TRANSIENT);sqlite3_bind_text(stmt,5,detail,-1,SQLITE_TRANSIENT);
        sqlite3_bind_int64(stmt,6,listParam);sqlite3_bind_int64(stmt,7,blocks);sqlite3_bind_int64(stmt,8,sizeKiB);
        sqlite3_bind_text(stmt,9,time,-1,SQLITE_TRANSIENT);sqlite3_bind_int64(stmt,10,account);sqlite3_bind_int(stmt,11,user);
        sqlite3_bind_text(stmt,12,game,-1,SQLITE_TRANSIENT);sqlite3_bind_int64(stmt,13,systemBlocks);
        rc=sqlite3_step(stmt);if(rc==SQLITE_DONE)rc=SQLITE_OK;
    }
    if(stmt)sqlite3_finalize(stmt);
    if(rc!=SQLITE_OK){SaveToolSaveIndexFinish((intptr_t)db,0);return rc;}
    *handle=(intptr_t)db;return SQLITE_OK;
}
