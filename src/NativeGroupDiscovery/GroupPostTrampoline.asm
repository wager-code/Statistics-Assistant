option casemap:none
EXTERN GroupObserve:PROC
EXTERN GroupOriginal:QWORD
.code
; The exact response parser takes its output record in R8. Observe only after
; the original returns. Do not interpret an unspecified return as a success flag.
GroupTrampoline PROC FRAME
    push rbx
    .pushreg rbx
    sub rsp,060h
    .allocstack 060h
    .endprolog
    mov rbx,r8
    call QWORD PTR [GroupOriginal]
    mov [rsp+020h],rax
    mov [rsp+028h],rdx
    movdqu [rsp+030h],xmm0
    xor ecx,ecx
    xor edx,edx
    mov r8,rbx
    xor r9d,r9d
    call GroupObserve
    movdqu xmm0,[rsp+030h]
    mov rdx,[rsp+028h]
    mov rax,[rsp+020h]
    add rsp,060h
    pop rbx
    ret
GroupTrampoline ENDP
END
