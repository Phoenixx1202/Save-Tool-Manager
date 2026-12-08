#pragma once
#include <stdint.h>
#include <stddef.h>
#include <string.h>

// Registry layout and activation values documented by ApolloSave-PS5/offact.
// user_id mapping: ps5-remoteplay-get-pin/main.c (see ACTIVATION.md).
namespace AccountActivation {
struct Registry {
    int (*getInt)(int,int*); int (*getStr)(int,char*,size_t); int (*getBin)(int,void*,size_t);
    int (*setInt)(int,int); int (*setStr)(int,const char*,size_t); int (*setBin)(int,const void*,size_t);
};
struct Snapshot { int user,slot,flags; uint64_t id; char type[17],name[33]; };
enum { Invalid=-11001, Missing=-11002, Ambiguous=-11003, Changed=-11004, ReadFailed=-11005,
       WriteFailed=-11006, VerifyFailed=-11007, RollbackFailed=-11008, Collision=-11009 };
inline int Key(int slot,int base){return base+(slot-1)*65536;}
inline bool Active(const Snapshot& s){return s.flags==4098||strcmp(s.type,"np")==0;}
inline int Read(Registry& r,int user,Snapshot& s){
    memset(&s,0,sizeof(s));if(user<=0||user==255)return Invalid;s.user=user;
    for(int i=1;i<=16;i++){int value=0;if(r.getInt(Key(i,125829376),&value)==0&&value==user){if(s.slot)return Ambiguous;s.slot=i;}}
    if(!s.slot)return Missing;
    if(r.getInt(Key(s.slot,125831168),&s.flags)!=0||r.getBin(Key(s.slot,125830400),&s.id,8)!=0||
       r.getStr(Key(s.slot,125874183),s.type,17)!=0||r.getStr(Key(s.slot,125829632),s.name,32)!=0)return ReadFailed;
    if(!memchr(s.type,0,17)||!memchr(s.name,0,32)||!s.name[0])return ReadFailed;
    return 0;
}
inline bool Same(const Snapshot& a,const Snapshot& b){return a.user==b.user&&a.slot==b.slot&&a.flags==b.flags&&a.id==b.id&&strcmp(a.type,b.type)==0&&strcmp(a.name,b.name)==0;}
inline int Activate(Registry& r,const Snapshot& expected){
    Snapshot before;int code=Read(r,expected.user,before);if(code)return code;
    if(!Same(before,expected))return Changed;
    if(Active(before))return 0;
    uint64_t id=before.id;
    if(!id){
        // Apollo's name-derived offline ID, used only for accounts without an ID.
        for(const char* p=before.name;*p;p++)id=0x100000001B3ULL*(id^static_cast<uint64_t>(*p));
        if(!id)return Invalid;
        for(int i=1;i<=16;i++){int uid=0;if(i==before.slot)continue;
            if(r.getInt(Key(i,125829376),&uid)!=0)return ReadFailed;
            if(uid<=0||uid==255)continue;uint64_t other=0;
            if(r.getBin(Key(i,125830400),&other,8)!=0)return ReadFailed;
            if(other==id)return Collision;
        }
    }
    const int slot=before.slot;char np[17]={ 'n','p',0 };
    bool ok=r.setBin(Key(slot,125830400),&id,8)==0;
    if(ok)ok=r.setStr(Key(slot,125874183),np,sizeof(np))==0;
    if(ok)ok=r.setInt(Key(slot,125831168),4098)==0;
    Snapshot after;int result=ok?VerifyFailed:WriteFailed;
    if(ok&&Read(r,before.user,after)==0&&after.slot==slot&&after.id==id&&after.flags==4098&&strcmp(after.type,"np")==0)return 0;
    // Restore all original fields and verify; never report a partial write as success.
    int current=0;if(r.getInt(Key(slot,125829376),&current)!=0||current!=before.user)return RollbackFailed;
    bool restored=r.setInt(Key(slot,125831168),before.flags)==0;
    restored=(r.setStr(Key(slot,125874183),before.type,sizeof(before.type))==0)&&restored;
    restored=(r.setBin(Key(slot,125830400),&before.id,8)==0)&&restored;
    return restored&&Read(r,before.user,after)==0&&Same(before,after)?result:RollbackFailed;
}
}
