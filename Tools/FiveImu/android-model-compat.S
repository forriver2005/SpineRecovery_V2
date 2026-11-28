// GNU libc's syscall ABI is used by the bundled Linux numerical libraries.
// Android applications do not have NUMA memory-policy APIs. Report them as
// unavailable before issuing a syscall; other calls retain normal behavior.
.text
.global syscall
.type syscall,%function
syscall:
    sub x9, x0, #235
    cmp x9, #2
    b.ls no_numa
    mov x8, x0
    mov x0, x1
    mov x1, x2
    mov x2, x3
    mov x3, x4
    mov x4, x5
    mov x5, x6
    mov x6, x7
    svc #0
    cmn x0, #4095
    b.cs store_errno
    ret
no_numa:
    mov x0, #-38
store_errno:
    stp x19, x30, [sp, #-16]!
    neg w19, w0
    bl __errno_location
    str w19, [x0]
    mov x0, #-1
    ldp x19, x30, [sp], #16
    ret
.size syscall, . - syscall
.section .note.GNU-stack,"",%progbits
