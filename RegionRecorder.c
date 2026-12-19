#ifndef UNICODE
#define UNICODE
#endif
#define _UNICODE
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <windowsx.h>
#include <shellapi.h>
#include <mmsystem.h>
#include <strsafe.h>
#include <stdio.h>
#include <stdlib.h>
#include <stdarg.h>
#include <string.h>

#define N 32
static HWND encoder,profile,notice;
static UINT fade;
static WCHAR progresspath[MAX_PATH], currentfile[MAX_PATH];
static HWND settings, quality, limitbox, behavior, audiomode, autobox, traybox;
static UINT taskmsg;
static BOOL intray, realexit;
static WCHAR ini[MAX_PATH];
static const WCHAR runkey[]=L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
static HWND mainw, overlay, sources, blocked, status, fps, cursor, format;
static HANDLE process, input;
static POINT a,b;
static BOOL dragging, stopping, closing, full;
static int vx,vy,vw,vh,n, audio_number[N];
static ULONGLONG started;
static WCHAR alternate[N][512];
static WCHAR names[N][512], ff[MAX_PATH], dir[MAX_PATH], logpath[MAX_PATH];
static WCHAR cmd[32768];
static BOOL cmdok;

static void add(const WCHAR *fmt,...){
    size_t i=wcslen(cmd); va_list ap; va_start(ap,fmt);
    if(FAILED(StringCchVPrintfW(cmd+i,32768-i,fmt,ap))) cmdok=FALSE;
    va_end(ap);
}
static void arg(const WCHAR *s){
    unsigned sl=0;
    if(cmd[0]) add(L" ");
    add(L"\"");
    for(;*s;s++){
        if(*s==L'\\'){sl++;continue;}
        unsigned k=sl+(*s==L'\"'?sl+1:0);
        while(k--) add(L"\\");
        sl=0; add(L"%lc",*s);
    }
    for(unsigned k=0;k<2*sl;k++) add(L"\\");
    add(L"\"");
}
static void resetcmd(void){cmd[0]=0;cmdok=TRUE;arg(ff);}
static BOOL spawn(HANDLE in,HANDLE out,PROCESS_INFORMATION *pi){
    STARTUPINFOW si={0}; si.cb=sizeof(si);si.dwFlags=STARTF_USESTDHANDLES;
    si.hStdInput=in;si.hStdOutput=out;si.hStdError=out;
    return cmdok && CreateProcessW(ff,cmd,NULL,NULL,TRUE,CREATE_NO_WINDOW,NULL,NULL,&si,pi);
}
static unsigned value(HWND c,unsigned fallback,unsigned max){
    WCHAR text[64],*end; GetWindowTextW(c,text,64);
    if(!text[0]||text[0]<L'0'||text[0]>L'9')return fallback;
    unsigned long v=wcstoul(text,&end,10);return *end||v>max?fallback:(unsigned)v;
}
static void saveint(const WCHAR *key,int v){WCHAR text[32];StringCchPrintfW(text,32,L"%d",v);WritePrivateProfileStringW(L"Settings",key,text,ini);}
static int pref(const WCHAR *key,int fallback){return (int)GetPrivateProfileIntW(L"Settings",key,fallback,ini);}
static BOOL checked(HWND h){return h && SendMessageW(h,BM_GETCHECK,0,0)==BST_CHECKED;}
static BOOL tray(BOOL enable){
    NOTIFYICONDATAW d={0};d.cbSize=sizeof(d);d.hWnd=mainw;d.uID=1;
    d.uFlags=NIF_MESSAGE|NIF_ICON|NIF_TIP;d.uCallbackMessage=WM_APP+1;d.hIcon=LoadIconW(NULL,IDI_APPLICATION);
    StringCchCopyW(d.szTip,128,process?L"Region Recorder — идёт запись":L"Region Recorder");
    if(!enable){if(intray)Shell_NotifyIconW(NIM_DELETE,&d);intray=FALSE;return TRUE;}
    intray=Shell_NotifyIconW(intray?NIM_MODIFY:NIM_ADD,&d);return intray;
}
static void refresh(void){
    int mode=(int)SendMessageW(audiomode,CB_GETCURSEL,0,0);
    if(mode>=2){
        SendMessageW(sources,LB_RESETCONTENT,0,0);SendMessageW(blocked,LB_RESETCONTENT,0,0);n=0;
        UINT count=mode==2?waveInGetNumDevs():waveOutGetNumDevs();
        for(UINT i=0;i<count;i++){
            WAVEINCAPSW in; WAVEOUTCAPSW out; const WCHAR *name=NULL;
            if(mode==2 && !waveInGetDevCapsW(i,&in,sizeof(in)))name=in.szPname;
            if(mode==3 && !waveOutGetDevCapsW(i,&out,sizeof(out)))name=out.szPname;
            if(name){SendMessageW(sources,LB_ADDSTRING,0,(LPARAM)name);SendMessageW(blocked,LB_ADDSTRING,0,(LPARAM)name); }
        }
        SetWindowTextW(status,L"WinMM: списки для сравнения; запись видео доступна без звука.");return;
    }
    SECURITY_ATTRIBUTES sa={sizeof(sa),NULL,TRUE};
    WCHAR tmp[MAX_PATH], path[MAX_PATH];
    HANDLE f,in; PROCESS_INFORMATION pi;
    if(!GetTempPathW(MAX_PATH,tmp)||!GetTempFileNameW(tmp,L"rrc",0,path))return;
    f=CreateFileW(path,GENERIC_READ|GENERIC_WRITE,FILE_SHARE_READ,&sa,CREATE_ALWAYS,FILE_ATTRIBUTE_TEMPORARY,NULL);
    in=CreateFileW(L"NUL",GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE,&sa,OPEN_EXISTING,0,NULL);
    resetcmd();add(L" -hide_banner -list_devices true -f dshow -i dummy");
    if(f!=INVALID_HANDLE_VALUE && in!=INVALID_HANDLE_VALUE && spawn(in,f,&pi)){
        if(WaitForSingleObject(pi.hProcess,4000)==WAIT_TIMEOUT){TerminateProcess(pi.hProcess,1);WaitForSingleObject(pi.hProcess,500);}
        CloseHandle(pi.hThread);CloseHandle(pi.hProcess);
        char data[65536]; DWORD got=0;
        SetFilePointer(f,0,NULL,FILE_BEGIN);ReadFile(f,data,sizeof(data)-1,&got,NULL);data[got]=0;
        SendMessageW(sources,LB_RESETCONTENT,0,0);SendMessageW(blocked,LB_RESETCONTENT,0,0);n=0;
        char *ctx=NULL;BOOL video=FALSE;
        for(char *line=strtok_s(data,"\r\n",&ctx);line && n<N;line=strtok_s(NULL,"\r\n",&ctx)){
            if(n && !video && strstr(line,"Alternative name")){
                char *q=strchr(line,'"'), *e=strrchr(line,'"');
                if(q&&e>q){*e=0;MultiByteToWideChar(CP_UTF8,0,q+1,-1,alternate[n-1],512);}
                continue;
            }
            char *last=strstr(line,"\" (audio)");
            char *first=strchr(line,'\"');
            if(!first||!last||last<=first+1){if(strstr(line," (video)"))video=TRUE;continue;}
            video=FALSE;
            *last=0;
            if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,first+1,-1,names[n],512) &&
               !MultiByteToWideChar(CP_ACP,0,first+1,-1,names[n],512))continue;
            alternate[n][0]=0;
            audio_number[n]=0;
            for(int j=0;j<n;j++)if(!wcscmp(names[j],names[n]))audio_number[n]++;
            n++;
        }
        for(int i=0;i<n;i++){
            WCHAR label[560];StringCchPrintfW(label,560,L"%ls [№%d]",names[i],audio_number[i]+1);
            const WCHAR *shown=mode==1&&alternate[i][0]?alternate[i]:label;
            SendMessageW(sources,LB_ADDSTRING,0,(LPARAM)shown);
            SendMessageW(blocked,LB_ADDSTRING,0,(LPARAM)shown);
        }
        SendMessageW(sources,LB_SETSEL,TRUE,-1);
        SetWindowTextW(status,n?L"Готово. По умолчанию выбраны все найденные аудиовходы.":L"Аудиовходы не найдены: запись будет без звука.");
    }else SetWindowTextW(status,L"Не удалось запустить ffmpeg.exe. Проверьте файл рядом с программой.");
    if(f!=INVALID_HANDLE_VALUE)CloseHandle(f);
    if(in!=INVALID_HANDLE_VALUE)CloseHandle(in);
    DeleteFileW(path);
}
static void applyformat(BOOL busy){
    BOOL gif=SendMessageW(format,CB_GETCURSEL,0,0)==2;
    for(int id=101;id<=104;id++)EnableWindow(GetDlgItem(mainw,id),!busy&&(id==104||!gif));
}
static void lockui(BOOL busy){
    for(int id=101;id<=107;id++)EnableWindow(GetDlgItem(mainw,id),!busy);
    EnableWindow(GetDlgItem(mainw,108),busy);
    EnableWindow(format,!busy);EnableWindow(GetDlgItem(mainw,110),!busy);applyformat(busy);
}
static void record(RECT r){
    unsigned rate=value(fps,0,240);
    if(!rate){MessageBoxW(mainw,L"Укажи FPS от 1 до 240 в настройках.",L"Region Recorder",MB_ICONWARNING);return;}
    int w=(r.right-r.left)&~1,h=(r.bottom-r.top)&~1;
    if(w<16||h<16){SetWindowTextW(status,L"Область слишком маленькая (минимум 16 × 16).");return;}
    SECURITY_ATTRIBUTES sa={sizeof(sa),NULL,TRUE};
    HANDLE rd=NULL,out=INVALID_HANDLE_VALUE; PROCESS_INFORMATION pi;
    int fmt=(int)SendMessageW(format,CB_GETCURSEL,0,0);
    BOOL gif=fmt==2;
    const WCHAR *ext=gif?L"gif":fmt==1?L"mkv":L"mp4";
    WCHAR file[MAX_PATH], spec[600], folder[MAX_PATH], pattern[MAX_PATH];
    const WCHAR *sub=gif?L"GIF":fmt==1?L"MKV":L"MP4";
    if(FAILED(StringCchPrintfW(folder,MAX_PATH,L"%ls\\%ls",dir,sub)) ||
       FAILED(StringCchPrintfW(pattern,MAX_PATH,L"%ls\\*.%ls",folder,ext)))return;
    if(!CreateDirectoryW(folder,NULL)&&GetLastError()!=ERROR_ALREADY_EXISTS){SetWindowTextW(status,L"Не удалось создать папку формата.");return;}
    WIN32_FIND_DATAW data; HANDLE find=FindFirstFileW(pattern,&data);unsigned long highest=0;
    if(find!=INVALID_HANDLE_VALUE){do{WCHAR *end;unsigned long id=wcstoul(data.cFileName,&end,10);if(*end==L'.'&&id>highest&&id<99999999)highest=id;}while(FindNextFileW(find,&data));FindClose(find);}
    if(FAILED(StringCchPrintfW(file,MAX_PATH,L"%ls\\%06lu.%ls",folder,highest+1,ext)))return;
    StringCchCopyW(currentfile,MAX_PATH,file);
    DeleteFileW(progresspath);
    resetcmd();add(L" -hide_banner -loglevel warning -n -stats_period 1 -progress");arg(progresspath);
    add(L" -f gdigrab -framerate %u -draw_mouse %d -offset_x %d -offset_y %d -video_size %dx%d -i desktop",
        gif?min(rate,12):rate,SendMessageW(cursor,BM_GETCHECK,0,0)==BST_CHECKED,r.left,r.top,w,h);
    int count=0;
    for(int i=0;!gif&&i<n;i++)if(SendMessageW(sources,LB_GETSEL,i,0)>0 && SendMessageW(blocked,LB_GETSEL,i,0)==0){
        BOOL alt=SendMessageW(audiomode,CB_GETCURSEL,0,0)==1 && alternate[i][0];
        StringCchPrintfW(spec,600,L"audio=%ls",alt?alternate[i]:names[i]);
        add(L" -f dshow -audio_device_number %d -i",alt?0:audio_number[i]);arg(spec);count++;
    }
    if(count){
        add(L" -filter_complex \"");
        for(int i=1;i<=count;i++)add(L"[%d:a]aresample=48000:async=1,aformat=channel_layouts=stereo[a%d];",i,i);
        for(int i=1;i<=count;i++)add(L"[a%d]",i);
        add(L"amix=inputs=%d:normalize=1[m]" L"\" -map 0:v -map \"[m]\" -c:a aac -b:a 192k",count);
    }else add(L" -map 0:v -an");
    if(gif) add(L" -vf \"scale=min(480\\,iw):-1:flags=area\" -c:v gif -loop 0");
    else {
        unsigned q=value(quality,20,51);
        switch(SendMessageW(encoder,CB_GETCURSEL,0,0)){
        case 1:add(L" -c:v h264_nvenc -rc vbr -cq %u -b:v 0 -pix_fmt yuv420p",q?q:1);break;
        case 2:add(L" -c:v h264_amf -rc cqp -qp_i %u -qp_p %u -pix_fmt nv12",q,q);break;
        case 3:add(L" -c:v h264_qsv -global_quality %u -pix_fmt nv12",q?q:1);break;
        default:add(L" -c:v libx264 -preset ultrafast -crf %u -pix_fmt yuv420p",q);break;
        }
        if(fmt!=1)add(L" -movflags +faststart");
    }
    unsigned mb=value(limitbox,0,100000);
    if(gif && (!mb||mb>19))add(L" -fs 19000000");
    else if(mb)add(L" -fs %llu",(unsigned long long)mb*1048576ULL);
    arg(file);
    if(CreatePipe(&rd,&input,&sa,0) && SetHandleInformation(input,HANDLE_FLAG_INHERIT,0)){
        out=CreateFileW(logpath,GENERIC_WRITE,FILE_SHARE_READ,&sa,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
        if(out!=INVALID_HANDLE_VALUE && spawn(rd,out,&pi)){
            CloseHandle(pi.hThread);process=pi.hProcess;started=GetTickCount64();stopping=FALSE;
            int action=(int)SendMessageW(behavior,CB_GETCURSEL,0,0);
            if(action==1)ShowWindow(mainw,SW_SHOW);
            else if(action==2&&tray(TRUE))ShowWindow(mainw,SW_HIDE);
            else ShowWindow(mainw,SW_SHOWMINNOACTIVE);
            lockui(TRUE);SetTimer(mainw,1,200,NULL);SetWindowTextW(status,L"Запуск FFmpeg…");
        }
    }
    if(rd)CloseHandle(rd);
    if(out!=INVALID_HANDLE_VALUE)CloseHandle(out);
    if(!process){if(input)CloseHandle(input);input=NULL;SetWindowTextW(status,L"Не удалось начать запись. Проверьте ffmpeg.exe и права на папку.");ShowWindow(mainw,SW_SHOW);}
}
static void stop(void){
    if(!process||stopping)return;
    stopping=TRUE;DWORD written;WriteFile(input,"q\n",2,&written,NULL);CloseHandle(input);input=NULL;
    SetWindowTextW(status,L"Сохраняю файл…");
}
static RECT region(void){RECT r={min(a.x,b.x),min(a.y,b.y),max(a.x,b.x),max(a.y,b.y)};return r;}
static void finishselect(HWND h,BOOL ok){
    RECT r=region();OffsetRect(&r,vx,vy);dragging=FALSE;overlay=NULL;
    DestroyWindow(h);
    if(ok){Sleep(120);record(r);}
    if(!process)ShowWindow(mainw,SW_SHOW);
}
static LRESULT CALLBACK selectproc(HWND h,UINT m,WPARAM w,LPARAM l){
    switch(m){
    case WM_KEYDOWN:if(w==VK_ESCAPE){finishselect(h,FALSE);return 0;}break;
    case WM_LBUTTONDOWN:a.x=GET_X_LPARAM(l);a.y=GET_Y_LPARAM(l);b=a;dragging=TRUE;SetCapture(h);return 0;
    case WM_MOUSEMOVE:if(dragging){b.x=GET_X_LPARAM(l);b.y=GET_Y_LPARAM(l);InvalidateRect(h,NULL,FALSE);}return 0;
    case WM_LBUTTONUP:if(dragging){b.x=GET_X_LPARAM(l);b.y=GET_Y_LPARAM(l);ReleaseCapture();finishselect(h,TRUE);}return 0;
    case WM_PAINT:{PAINTSTRUCT ps;HDC dc=BeginPaint(h,&ps);RECT r;
        GetClientRect(h,&r);FillRect(dc,&r,(HBRUSH)GetStockObject(BLACK_BRUSH));
        if(dragging){r=region();FrameRect(dc,&r,(HBRUSH)GetStockObject(WHITE_BRUSH));}
        EndPaint(h,&ps);return 0;}
    }return DefWindowProcW(h,m,w,l);
}
static HWND ctl(HWND h,const WCHAR *cls,const WCHAR *text,DWORD style,int x,int y,int w,int ht,int id){
    HWND c=CreateWindowW(cls,text,WS_CHILD|WS_VISIBLE|style,x,y,w,ht,h,(HMENU)(INT_PTR)id,GetModuleHandleW(NULL),NULL);
    SendMessageW(c,WM_SETFONT,(WPARAM)GetStockObject(DEFAULT_GUI_FONT),TRUE);return c;
}
static void folders(void){
    const WCHAR *labels[]={L"MP4",L"MKV",L"GIF"};WCHAR path[MAX_PATH];
    for(int i=0;i<3;i++)if(SUCCEEDED(StringCchPrintfW(path,MAX_PATH,L"%ls\\%ls",dir,labels[i])))CreateDirectoryW(path,NULL);
}
static double measured(void){
    HANDLE h=CreateFileW(progresspath,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,NULL,OPEN_EXISTING,0,NULL);
    if(h==INVALID_HANDLE_VALUE)return 0;
    LARGE_INTEGER size,pos; char b[4097];DWORD got=0;
    if(GetFileSizeEx(h,&size)){pos.QuadPart=size.QuadPart>4096?size.QuadPart-4096:0;SetFilePointerEx(h,pos,NULL,FILE_BEGIN);ReadFile(h,b,4096,&got,NULL);}
    CloseHandle(h);b[got]=0;double v=0;
    for(char *p=b;(p=strstr(p,"fps="));p+=4)v=strtod(p+4,NULL);
    return v;
}
static void toast(HWND h){
    if(notice)DestroyWindow(notice);RECT r;SystemParametersInfoW(SPI_GETWORKAREA,0,&r,0);
    notice=CreateWindowExW(WS_EX_LAYERED|WS_EX_TOPMOST|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE,L"STATIC",L"Запись сохранена",WS_POPUP|WS_BORDER|SS_CENTER|SS_CENTERIMAGE,r.right-255,r.bottom-78,235,54,h,NULL,GetModuleHandleW(NULL),NULL);
    if(notice){SendMessageW(notice,WM_SETFONT,(WPARAM)GetStockObject(DEFAULT_GUI_FONT),TRUE);fade=0;SetLayeredWindowAttributes(notice,0,0,LWA_ALPHA);ShowWindow(notice,SW_SHOWNOACTIVATE);SetTimer(h,2,25,NULL);}
}
static LRESULT CALLBACK app(HWND h,UINT m,WPARAM w,LPARAM l){
    if(taskmsg && m==taskmsg && intray){intray=FALSE;if(!tray(TRUE))ShowWindow(h,SW_RESTORE);return 0;}
    switch(m){
    case WM_SIZE:if(w==SIZE_MINIMIZED && checked(traybox) && tray(TRUE))ShowWindow(h,SW_HIDE);return 0;
    case WM_APP+1:
        if(l==WM_LBUTTONUP || l==WM_LBUTTONDBLCLK){tray(FALSE);ShowWindow(h,SW_RESTORE);SetForegroundWindow(h);}
        else if(l==WM_RBUTTONUP){POINT pos;GetCursorPos(&pos);HMENU menu=CreatePopupMenu();
            AppendMenuW(menu,MF_STRING,1,L"Открыть");if(process)AppendMenuW(menu,MF_STRING,2,L"Стоп");AppendMenuW(menu,MF_STRING,3,L"Выход");
            SetForegroundWindow(h);UINT id=TrackPopupMenu(menu,TPM_RETURNCMD|TPM_RIGHTBUTTON,pos.x,pos.y,0,h,NULL);DestroyMenu(menu);
            if(id==1){tray(FALSE);ShowWindow(h,SW_RESTORE);}if(id==2)stop();if(id==3){realexit=TRUE;SendMessageW(h,WM_CLOSE,0,0);}
        }return 0;
    case WM_CREATE:
        ctl(h,L"STATIC",L"Записывать: аудиовходы DirectShow",0,12,12,275,20,0);
        ctl(h,L"STATIC",L"Не записывать (имеет приоритет)",0,300,12,275,20,0);
        sources=ctl(h,L"LISTBOX",L"",WS_BORDER|WS_VSCROLL|WS_TABSTOP|LBS_MULTIPLESEL,12,34,275,145,101);
        blocked=ctl(h,L"LISTBOX",L"",WS_BORDER|WS_VSCROLL|WS_TABSTOP|LBS_MULTIPLESEL,300,34,275,145,102);
        ctl(h,L"BUTTON",L"Обновить аудио",WS_TABSTOP,12,183,135,28,103);
        ctl(h,L"BUTTON",L"Настройки",WS_TABSTOP,151,183,100,28,110);
        cursor=ctl(h,L"BUTTON",L"Показывать курсор",BS_AUTOCHECKBOX|WS_TABSTOP,255,183,155,28,105);SendMessageW(cursor,BM_SETCHECK,BST_CHECKED,0);
        ctl(h,L"BUTTON",L"Папка записей",WS_TABSTOP,425,183,150,28,106);
        ctl(h,L"BUTTON",L"Выбрать область и начать",WS_TABSTOP,12,223,246,33,107);
        ctl(h,L"BUTTON",L"Стоп",WS_TABSTOP,270,223,100,33,108);
        full=RegisterHotKey(h,1,MOD_CONTROL|MOD_SHIFT|MOD_NOREPEAT,VK_F9);
        ctl(h,L"STATIC",full?L"Стоп: Ctrl+Shift+F9":L"Стоп: вернитесь к окну",0,380,231,195,22,0);
        ctl(h,L"STATIC",L"Формат:",0,12,273,65,21,0);
        format=ctl(h,L"COMBOBOX",L"",CBS_DROPDOWNLIST|WS_TABSTOP,80,269,225,120,109);
        SendMessageW(format,CB_ADDSTRING,0,(LPARAM)L"MP4");
        SendMessageW(format,CB_ADDSTRING,0,(LPARAM)L"MKV");
        SendMessageW(format,CB_ADDSTRING,0,(LPARAM)L"GIF (без звука)");
        SendMessageW(format,CB_SETCURSEL,0,0);
        status=ctl(h,L"STATIC",L"",0,12,304,565,43,0);return 0;
    case WM_COMMAND:
        if(LOWORD(w)==109&&HIWORD(w)==CBN_SELCHANGE){applyformat(process!=NULL);return 0;}
        if(HIWORD(w)!=BN_CLICKED)break;
        switch(LOWORD(w)){
        case 103:refresh();return 0;
        case 110:ShowWindow(settings,SW_SHOW);SetForegroundWindow(settings);return 0;
        case 106:folders();ShellExecuteW(h,L"open",dir,NULL,NULL,SW_SHOWNORMAL);return 0;
        case 107:if(!process&&!overlay&&!IsWindowVisible(settings)){
            vx=GetSystemMetrics(SM_XVIRTUALSCREEN);vy=GetSystemMetrics(SM_YVIRTUALSCREEN);
            vw=GetSystemMetrics(SM_CXVIRTUALSCREEN);vh=GetSystemMetrics(SM_CYVIRTUALSCREEN);
            ShowWindow(h,SW_HIDE);
            overlay=CreateWindowExW(WS_EX_LAYERED|WS_EX_TOPMOST|WS_EX_TOOLWINDOW,L"RRSelect",L"",WS_POPUP,vx,vy,vw,vh,NULL,NULL,GetModuleHandleW(NULL),NULL);
            if(overlay){SetLayeredWindowAttributes(overlay,0,105,LWA_ALPHA);ShowWindow(overlay,SW_SHOW);SetForegroundWindow(overlay);SetFocus(overlay);}
            else ShowWindow(h,SW_SHOW);
        }return 0;
        case 108:stop();return 0;
        }break;
    case WM_HOTKEY:stop();return 0;
    case WM_TIMER:if(w==2){
        if(++fade>=100){KillTimer(h,2);DestroyWindow(notice);notice=NULL;}
        else SetLayeredWindowAttributes(notice,0,(BYTE)(fade<8?fade*31:fade>88?(100-fade)*21:248),LWA_ALPHA);
        return 0;
    }if(process){
        if(WaitForSingleObject(process,0)==WAIT_OBJECT_0){
            DWORD rc=1;GetExitCodeProcess(process,&rc);CloseHandle(process);process=NULL;
            if(input){CloseHandle(input);input=NULL;}KillTimer(h,1);lockui(FALSE);
            tray(FALSE);ShowWindow(h,SW_RESTORE);
            SetWindowTextW(status,rc?L"Ошибка FFmpeg. Откройте Папку записей → ffmpeg.log.":L"Запись сохранена. Откройте Папку записей.");
            if(closing)DestroyWindow(h);else if(!rc)toast(h);
        }else if(!stopping){WCHAR text[100];unsigned sec=(unsigned)((GetTickCount64()-started)/1000);
            WIN32_FILE_ATTRIBUTE_DATA fd;unsigned mib=0;
            if(GetFileAttributesExW(currentfile,GetFileExInfoStandard,&fd))mib=(unsigned)((((ULONGLONG)fd.nFileSizeHigh<<32)|fd.nFileSizeLow)/1048576);
            unsigned tenths=(unsigned)(measured()*10);
            StringCchPrintfW(text,100,L"Запись: %02u:%02u:%02u  |  FFmpeg: %u.%u FPS  |  %u МиБ",sec/3600,(sec/60)%60,sec%60,tenths/10,tenths%10,mib);SetWindowTextW(status,text);}
    }return 0;
    case WM_CLOSE:if(!realexit&&checked(traybox)&&tray(TRUE)){ShowWindow(h,SW_HIDE);return 0;}if(process){closing=TRUE;stop();return 0;}break;
    case WM_DESTROY:tray(FALSE);UnregisterHotKey(h,1);PostQuitMessage(0);return 0;
    }return DefWindowProcW(h,m,w,l);
}
static void numeric(HWND c,unsigned n){WCHAR t[16];StringCchPrintfW(t,16,L"%u",n);SetWindowTextW(c,t);}
static BOOL setstartup(BOOL on){
    HKEY key; WCHAR exe[MAX_PATH],data[MAX_PATH];
    if(RegCreateKeyExW(HKEY_CURRENT_USER,runkey,0,NULL,0,KEY_SET_VALUE,NULL,&key,NULL)!=ERROR_SUCCESS)return FALSE;
    LONG rc;
    if(on){DWORD len=GetModuleFileNameW(NULL,exe,MAX_PATH);
        if(!len||len>=MAX_PATH||FAILED(StringCchPrintfW(data,MAX_PATH,L"\"%ls\"",exe)))rc=ERROR_INVALID_PARAMETER;
        else rc=RegSetValueExW(key,L"RegionRecorder",0,REG_SZ,(const BYTE*)data,(DWORD)((wcslen(data)+1)*sizeof(WCHAR)));
    }else{rc=RegDeleteValueW(key,L"RegionRecorder");if(rc==ERROR_FILE_NOT_FOUND)rc=ERROR_SUCCESS;}
    RegCloseKey(key);return rc==ERROR_SUCCESS;
}
static LRESULT CALLBACK settingsproc(HWND h,UINT m,WPARAM w,LPARAM l){
    switch(m){
    case WM_CLOSE:SendMessageW(h,WM_COMMAND,MAKEWPARAM(201,BN_CLICKED),0);return 0;
    case WM_CREATE:{
        ctl(h,L"STATIC",L"Запись видео",0,16,12,390,20,0);
        ctl(h,L"STATIC",L"FPS (1–240; GIF до 12)",0,16,42,255,22,0);
        fps=ctl(h,L"COMBOBOX",L"",WS_TABSTOP|CBS_DROPDOWN|WS_VSCROLL,274,40,130,220,104);
        const WCHAR *rates[]={L"15",L"24",L"30",L"48",L"50",L"60",L"90",L"120",L"144",L"145",L"160",L"165",L"240"};
        for(unsigned i=0;i<sizeof(rates)/sizeof(rates[0]);i++)SendMessageW(fps,CB_ADDSTRING,0,(LPARAM)rates[i]);numeric(fps,pref(L"FPS",30));
        ctl(h,L"STATIC",L"Качество CRF (0–51; меньше лучше)",0,16,75,255,22,0);
        quality=ctl(h,L"EDIT",L"",WS_TABSTOP|WS_BORDER|ES_NUMBER,274,72,130,24,0);numeric(quality,pref(L"CRF",20));
        ctl(h,L"STATIC",L"Лимит, МиБ (0 — без ограничения)",0,16,107,255,22,0);
        limitbox=ctl(h,L"EDIT",L"",WS_TABSTOP|WS_BORDER|ES_NUMBER,274,104,130,24,0);numeric(limitbox,pref(L"Limit",0));
        ctl(h,L"STATIC",L"Окно при старте записи",0,16,150,255,22,0);
        behavior=ctl(h,L"COMBOBOX",L"",WS_TABSTOP|CBS_DROPDOWNLIST,230,147,174,130,0);
        SendMessageW(behavior,CB_ADDSTRING,0,(LPARAM)L"Свернуть");SendMessageW(behavior,CB_ADDSTRING,0,(LPARAM)L"Оставить открытым");SendMessageW(behavior,CB_ADDSTRING,0,(LPARAM)L"Скрыть в трей");SendMessageW(behavior,CB_SETCURSEL,pref(L"Window",0),0);
        autobox=ctl(h,L"BUTTON",L"Запускать при входе в Windows",BS_AUTOCHECKBOX|WS_TABSTOP,16,182,388,23,0);
        traybox=ctl(h,L"BUTTON",L"При закрытии / сворачивании — в трей",BS_AUTOCHECKBOX|WS_TABSTOP,16,209,388,23,0);
        HKEY key;BOOL on=FALSE;if(RegOpenKeyExW(HKEY_CURRENT_USER,runkey,0,KEY_QUERY_VALUE,&key)==ERROR_SUCCESS){on=RegQueryValueExW(key,L"RegionRecorder",NULL,NULL,NULL,NULL)==ERROR_SUCCESS;RegCloseKey(key);}
        SendMessageW(autobox,BM_SETCHECK,on?BST_CHECKED:BST_UNCHECKED,0);SendMessageW(traybox,BM_SETCHECK,pref(L"Tray",0)?BST_CHECKED:BST_UNCHECKED,0);
        ctl(h,L"STATIC",L"Режим списка аудио",0,16,250,140,22,0);
        audiomode=ctl(h,L"COMBOBOX",L"",WS_TABSTOP|CBS_DROPDOWNLIST,157,247,247,150,0);
        const WCHAR *modes[]={L"DirectShow: имена",L"DirectShow: идентификаторы",L"WinMM: входы (диагностика)",L"WinMM: выходы (диагностика)"};
        for(int i=0;i<4;i++)SendMessageW(audiomode,CB_ADDSTRING,0,(LPARAM)modes[i]);SendMessageW(audiomode,CB_SETCURSEL,pref(L"Audio",0),0);
        ctl(h,L"STATIC",L"Кодировщик H.264",0,16,283,150,22,0);
        encoder=ctl(h,L"COMBOBOX",L"",WS_TABSTOP|CBS_DROPDOWNLIST,175,280,229,125,0);
        const WCHAR *encs[]={L"CPU: x264",L"NVIDIA: NVENC",L"AMD: AMF",L"Intel: Quick Sync"};
        for(int i=0;i<4;i++)SendMessageW(encoder,CB_ADDSTRING,0,(LPARAM)encs[i]);SendMessageW(encoder,CB_SETCURSEL,pref(L"Encoder",0),0);
        ctl(h,L"STATIC",L"Пресеты записи",0,16,315,150,22,0);
        profile=ctl(h,L"COMBOBOX",L"",WS_TABSTOP|CBS_DROPDOWNLIST,175,312,130,130,202);
        const WCHAR *profiles[]={L"Рабочий стол",L"Игра",L"GIF ≤20 МБ"};
        for(int i=0;i<3;i++)SendMessageW(profile,CB_ADDSTRING,0,(LPARAM)profiles[i]);SendMessageW(profile,CB_SETCURSEL,0,0);
        ctl(h,L"BUTTON",L"Загрузить",WS_TABSTOP,312,311,92,25,203);
        ctl(h,L"BUTTON",L"Применить и закрыть",WS_TABSTOP,218,349,186,31,201);return 0;
    }
    case WM_COMMAND:if(LOWORD(w)==203&&HIWORD(w)==BN_CLICKED){
        int i=(int)SendMessageW(profile,CB_GETCURSEL,0,0);
        numeric(fps,i==2?10:i==1?60:30);numeric(quality,i==1?22:20);numeric(limitbox,0);
        SendMessageW(format,CB_SETCURSEL,i==2?2:0,0);applyformat(FALSE);return 0;
    }if(LOWORD(w)==201&&HIWORD(w)==BN_CLICKED){
        unsigned r=value(fps,0,240),q=value(quality,99,51),b=value(limitbox,100001,100000);
        if(!r||q>51||b>100000){MessageBoxW(h,L"Допустимо: FPS 1–240, CRF 0–51, лимит 0–100000 МиБ.",L"Настройки",MB_ICONWARNING);return 0;}
        if(!setstartup(checked(autobox))){MessageBoxW(h,L"Не удалось обновить автозапуск.",L"Настройки",MB_ICONWARNING);return 0;}
        int mode=(int)SendMessageW(audiomode,CB_GETCURSEL,0,0),old=pref(L"Audio",0);
        saveint(L"Encoder",(int)SendMessageW(encoder,CB_GETCURSEL,0,0));saveint(L"FPS",r);saveint(L"CRF",q);saveint(L"Limit",b);saveint(L"Window",(int)SendMessageW(behavior,CB_GETCURSEL,0,0));saveint(L"Tray",checked(traybox));saveint(L"Audio",mode);
        ShowWindow(h,SW_HIDE);if(mode!=old)refresh();return 0;
    }break;
    }return DefWindowProcW(h,m,w,l);
}
int WINAPI wWinMain(HINSTANCE hi,HINSTANCE prev,PWSTR args,int show){
    (void)prev;(void)args;
    SetProcessDPIAware();
    DWORD len=GetModuleFileNameW(NULL,ff,MAX_PATH);
    if(!len||len>=MAX_PATH)return 1;
    WCHAR *slash=wcsrchr(ff,L'\\');if(!slash)return 1;slash[1]=0;
    if(FAILED(StringCchCatW(ff,MAX_PATH,L"ffmpeg.exe")))return 1;
    len=GetEnvironmentVariableW(L"LOCALAPPDATA",dir,MAX_PATH);
    if(!len||len>=MAX_PATH||FAILED(StringCchCatW(dir,MAX_PATH,L"\\RegionRecorder")))return 1;
    if(!CreateDirectoryW(dir,NULL)&&GetLastError()!=ERROR_ALREADY_EXISTS){MessageBoxW(NULL,L"Не удалось создать папку записей.",L"Region Recorder",MB_ICONERROR);return 1;}
    if(FAILED(StringCchPrintfW(logpath,MAX_PATH,L"%ls\\ffmpeg.log",dir)))return 1;
    if(FAILED(StringCchPrintfW(ini,MAX_PATH,L"%ls\\settings.ini",dir)))return 1;
    if(FAILED(StringCchPrintfW(progresspath,MAX_PATH,L"%ls\\progress.txt",dir)))return 1;
    folders();
    taskmsg=RegisterWindowMessageW(L"TaskbarCreated");
    WNDCLASSW c={0};c.hInstance=hi;c.lpfnWndProc=app;c.lpszClassName=L"RRMain";c.hCursor=LoadCursorW(NULL,IDC_ARROW);c.hbrBackground=(HBRUSH)(COLOR_BTNFACE+1);
    if(!RegisterClassW(&c))return 1;
    c.lpfnWndProc=selectproc;c.lpszClassName=L"RRSelect";c.hCursor=LoadCursorW(NULL,IDC_CROSS);c.hbrBackground=NULL;
    if(!RegisterClassW(&c))return 1;
    mainw=CreateWindowW(L"RRMain",L"Region Recorder — запись области",WS_OVERLAPPED|WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX,CW_USEDEFAULT,CW_USEDEFAULT,605,392,NULL,NULL,hi,NULL);
    if(!mainw)return 1;
    c.lpfnWndProc=settingsproc;c.lpszClassName=L"RRSettings";c.hbrBackground=(HBRUSH)(COLOR_BTNFACE+1);c.hCursor=LoadCursorW(NULL,IDC_ARROW);
    if(!RegisterClassW(&c))return 1;
    settings=CreateWindowW(L"RRSettings",L"Настройки Region Recorder",WS_POPUP|WS_CAPTION|WS_SYSMENU,CW_USEDEFAULT,CW_USEDEFAULT,445,435,mainw,NULL,hi,NULL);
    if(!settings)return 1;ShowWindow(mainw,show);UpdateWindow(mainw);lockui(FALSE);refresh();
    MSG msg;int rc;while((rc=GetMessageW(&msg,NULL,0,0))>0){if(overlay||!IsDialogMessageW(IsWindowVisible(settings)?settings:mainw,&msg)){TranslateMessage(&msg);DispatchMessageW(&msg);}}return rc<0?1:(int)msg.wParam;
}
