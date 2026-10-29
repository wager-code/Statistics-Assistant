option casemap:none
EXTERN ReceiverObserve:PROC
EXTERN ReceiverOriginal:QWORD
.code
ReceiverTrampoline PROC FRAME
    pushfq
    .allocstack 8
    sub rsp,0C0h
    .allocstack 0C0h
    .endprolog
    mov [rsp+020h],rax
    mov [rsp+028h],rcx
    mov [rsp+030h],rdx
    mov [rsp+038h],r8
    mov [rsp+040h],r9
    mov [rsp+048h],r10
    mov [rsp+050h],r11
    movdqu [rsp+060h],xmm0
    movdqu [rsp+070h],xmm1
    movdqu [rsp+080h],xmm2
    movdqu [rsp+090h],xmm3
    movdqu [rsp+0A0h],xmm4
    movdqu [rsp+0B0h],xmm5
    call ReceiverObserve
    movdqu xmm0,[rsp+060h]
    movdqu xmm1,[rsp+070h]
    movdqu xmm2,[rsp+080h]
    movdqu xmm3,[rsp+090h]
    movdqu xmm4,[rsp+0A0h]
    movdqu xmm5,[rsp+0B0h]
    mov rax,[rsp+020h]
    mov rcx,[rsp+028h]
    mov rdx,[rsp+030h]
    mov r8,[rsp+038h]
    mov r9,[rsp+040h]
    mov r10,[rsp+048h]
    mov r11,[rsp+050h]
    add rsp,0C0h
    popfq
    jmp QWORD PTR [ReceiverOriginal]
ReceiverTrampoline ENDP
END
