#pragma once
#include <stdint.h>
#include <stddef.h>

namespace StorageSpace {
// PS5/FreeBSD statfs ABI prefix; remaining fields are not consumed.
// Verified against ps5-payload-dev/sdk include/freebsd/sys/mount.h.
// A full 1024-byte output buffer accommodates the 472-byte statfs structure.
struct Stats {
    uint32_t version,type;
    uint64_t flags,blockSize,ioSize,blocks,freeBlocks;
    int64_t availableBlocks;
    unsigned char unused[968];
};
static_assert(offsetof(Stats,availableBlocks)==48,"statfs ABI offset");
static_assert(sizeof(Stats)==1024,"statfs output buffer");
inline int64_t Available(const Stats& s){
    if(s.version!=0x20030518 || !s.blockSize || s.freeBlocks>s.blocks)return -1;
    // Reserved blocks are not available. Zero/negative is never replaced by bfree.
    if(s.availableBlocks<=0)return 0;
    uint64_t n=(uint64_t)s.availableBlocks;
    if(n>s.freeBlocks || n>(uint64_t)INT64_MAX/s.blockSize)return -1;
    return (int64_t)(n*s.blockSize);
}
}
