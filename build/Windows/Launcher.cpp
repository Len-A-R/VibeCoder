#define UNICODE
#define _UNICODE
#define NETHOST_USE_AS_STATIC
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <commctrl.h>
#include <winhttp.h>
#include <bcrypt.h>
#include <compressapi.h>
#include <strsafe.h>
#include <stdio.h>
#include <hostfxr.h>
#include <nethost.h>

#pragma comment(linker,"/manifestdependency:\"type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='amd64' publicKeyToken='6595b64144ccf1df' language='*'\"")

// The build emits a manifest and one compressed RCDATA resource per published file.
typedef struct { int id; const wchar_t* name; DWORD size; const char* hash; } Asset;
#include "Payload.h"

static const wchar_t title[]=L"VibeCoder";
static const wchar_t runtimePath[]=L"/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe";
static const char runtimeHash[]=
 "1e4789b5cae57483bf4f2f1e8fe7580e0fec466fb440eefd39230765b2eed77f"
 "32bcbe661ca3bc68450446ffb082798c3e628a0388f53096a738a464bf13d58d";

static int error(const wchar_t* message)
{
    MessageBoxW(NULL,message,title,MB_ICONERROR|MB_OK);
    return 1;
}

static BOOL matches(BCRYPT_ALG_HANDLE alg,const BYTE* data,DWORD size,const char* expected)
{
    BYTE hash[64];
    const char digits[]="0123456789abcdef";
    DWORD bytes=(DWORD)strlen(expected)/2;
    if(bytes==0 || bytes>sizeof(hash) || BCryptHash(alg,NULL,0,(BYTE*)data,size,hash,bytes)!=0)return FALSE;
    for(DWORD i=0;i<bytes;i++)
        if(expected[2*i]!=digits[hash[i]>>4] || expected[2*i+1]!=digits[hash[i]&15])return FALSE;
    return TRUE;
}

static BOOL storeFile(const wchar_t* path,const BYTE* data,DWORD size)
{
    HANDLE file=CreateFileW(path,GENERIC_WRITE,0,NULL,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,NULL);
    if(file==INVALID_HANDLE_VALUE)return FALSE;
    DWORD written=0;
    BOOL ok=WriteFile(file,data,size,&written,NULL)&&written==size;
    CloseHandle(file);
    return ok;
}

// Cache is per user and per payload. Never trust a cached DLL based on its name alone.
static BOOL extract(const wchar_t* root,const Asset* item,DECOMPRESSOR_HANDLE unpack)
{
    wchar_t path[1024],tmp[1050];
    if(FAILED(StringCchPrintfW(path,ARRAYSIZE(path),L"%s\\%s",root,item->name)))return FALSE;
    for(wchar_t* p=path+wcslen(root)+1;*p;p++)if(*p==L'\\'){
        *p=0;
        BOOL ok=CreateDirectoryW(path,NULL)||GetLastError()==ERROR_ALREADY_EXISTS;
        *p=L'\\';
        if(!ok)return FALSE;
    }
    BYTE* buffer=(BYTE*)HeapAlloc(GetProcessHeap(),0,item->size+1);
    if(!buffer)return FALSE;
    BOOL ok=FALSE;
    HANDLE existing=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ,NULL,OPEN_EXISTING,
        FILE_FLAG_OPEN_REPARSE_POINT|FILE_FLAG_SEQUENTIAL_SCAN,NULL);
    if(existing!=INVALID_HANDLE_VALUE){
        DWORD n=0;
        ok=ReadFile(existing,buffer,item->size+1,&n,NULL)&&n==item->size&&
            matches(BCRYPT_SHA256_ALG_HANDLE,buffer,n,item->hash);
        CloseHandle(existing);
    }
    if(!ok){
        HRSRC res=FindResourceW(NULL,MAKEINTRESOURCEW(item->id),RT_RCDATA);
        SIZE_T n=0;
        if(res&&Decompress(unpack,LockResource(LoadResource(NULL,res)),SizeofResource(NULL,res),
            buffer,item->size,&n)&&n==item->size&&matches(BCRYPT_SHA256_ALG_HANDLE,buffer,item->size,item->hash)){
            StringCchPrintfW(tmp,ARRAYSIZE(tmp),L"%s.%lu.tmp",path,GetCurrentProcessId());
            if(storeFile(tmp,buffer,item->size)){
                ok=MoveFileExW(tmp,path,MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH);
                if(!ok)DeleteFileW(tmp);
            }
        }
    }
    HeapFree(GetProcessHeap(),0,buffer);
    return ok;
}

// Firewall rules are tied to the executable path. Materialize the listener at
// a stable per-user path only when sharing starts. Keep map helpers versioned.
extern "C" __declspec(dllexport) BOOL WINAPI PrepareDeviceHost(const wchar_t* root)
{
    DECOMPRESSOR_HANDLE unpack=NULL;
    if(!CreateDecompressor(COMPRESS_ALGORITHM_LZMS,NULL,&unpack))return FALSE;
    BOOL ok=TRUE;
    for(size_t i=0;i<ARRAYSIZE(assets)&&ok;i++)
        if(wcsncmp(assets[i].name,L"Server\\",7)==0)ok=extract(root,&assets[i],unpack);
    CloseDecompressor(unpack);
    return ok;
}

static BOOL prepare(wchar_t* app,size_t capacity)
{
    PWSTR local=NULL;
    if(FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData,0,NULL,&local)))return FALSE;
    wchar_t root[960];
    HRESULT hr=StringCchPrintfW(root,ARRAYSIZE(root),L"%s\\VibeCoder.Cache\\%s",local,packageId);
    CoTaskMemFree(local);
    if(FAILED(hr))return FALSE;
    int result=SHCreateDirectoryExW(NULL,root,NULL);
    if(result!=ERROR_SUCCESS&&result!=ERROR_ALREADY_EXISTS&&result!=ERROR_FILE_EXISTS)return FALSE;
    DECOMPRESSOR_HANDLE unpack=NULL;
    if(!CreateDecompressor(COMPRESS_ALGORITHM_LZMS,NULL,&unpack))return FALSE;
    BOOL ok=TRUE;
    for(size_t i=0;i<ARRAYSIZE(assets)&&ok;i++)ok=extract(root,&assets[i],unpack);
    CloseDecompressor(unpack);
    return ok&&SUCCEEDED(StringCchPrintfW(app,capacity,L"%s\\VibeCoder.dll",root));
}

static int download(const wchar_t* target)
{
    HINTERNET session=NULL,connection=NULL,request=NULL;
    IProgressDialog* progress=NULL;
    BYTE* data=NULL;
    DWORD status=0,length=0,n=sizeof(DWORD);
    int result=ERROR_INSTALL_FAILURE;
    if(FAILED(CoCreateInstance(CLSID_ProgressDialog,NULL,CLSCTX_INPROC_SERVER,
        IID_IProgressDialog,(void**)&progress)))goto finish;
    progress->SetTitle(title);
    progress->SetLine(1,L"Загрузка .NET Desktop Runtime 10 x64",FALSE,NULL);
    progress->SetLine(2,L"Источник — builds.dotnet.microsoft.com",FALSE,NULL);
    progress->StartProgressDialog(NULL,NULL,PROGDLG_AUTOTIME,NULL);
    session=WinHttpOpen(L"VibeCoder/1.0",WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY,NULL,NULL,0);
    if(!session)goto finish;
    WinHttpSetTimeouts(session,12000,15000,15000,30000);
    connection=WinHttpConnect(session,L"builds.dotnet.microsoft.com",INTERNET_DEFAULT_HTTPS_PORT,0);
    if(!connection)goto finish;
    request=WinHttpOpenRequest(connection,L"GET",runtimePath,NULL,NULL,NULL,WINHTTP_FLAG_SECURE);
    if(!request||!WinHttpSendRequest(request,NULL,0,NULL,0,0,0)||!WinHttpReceiveResponse(request,NULL))goto finish;
    if(!WinHttpQueryHeaders(request,WINHTTP_QUERY_STATUS_CODE|WINHTTP_QUERY_FLAG_NUMBER,NULL,&status,&n,NULL)||status!=200)goto finish;
    n=sizeof(DWORD);
    if(!WinHttpQueryHeaders(request,WINHTTP_QUERY_CONTENT_LENGTH|WINHTTP_QUERY_FLAG_NUMBER,NULL,&length,&n,NULL)
        ||length<1000000||length>150000000)goto finish;
    data=(BYTE*)HeapAlloc(GetProcessHeap(),0,length);
    if(!data)goto finish;
    for(DWORD pos=0;pos<length;){
        if(progress->HasUserCancelled()){result=ERROR_CANCELLED;goto finish;}
        if(!WinHttpReadData(request,data+pos,min(length-pos,131072),&n)||!n)goto finish;
        pos+=n;
        progress->SetProgress64(pos,length);
    }
    if(progress->HasUserCancelled()){result=ERROR_CANCELLED;goto finish;}
    if(!matches(BCRYPT_SHA512_ALG_HANDLE,data,length,runtimeHash)){result=ERROR_CRC;goto finish;}
    if(storeFile(target,data,length))result=ERROR_SUCCESS;
finish:
    if(progress){progress->StopProgressDialog();progress->Release();}
    if(data)HeapFree(GetProcessHeap(),0,data);
    if(request)WinHttpCloseHandle(request);
    if(connection)WinHttpCloseHandle(connection);
    if(session)WinHttpCloseHandle(session);
    return result;
}

static BOOL installRuntime(void)
{
    wchar_t temp[MAX_PATH],dir[MAX_PATH],setup[MAX_PATH],id[40];
    GUID guid;
    DWORD n=GetTempPathW(ARRAYSIZE(temp),temp);
    if(!n||n>=ARRAYSIZE(temp)||FAILED(CoCreateGuid(&guid))||!StringFromGUID2(guid,id,ARRAYSIZE(id))||
        FAILED(StringCchPrintfW(dir,ARRAYSIZE(dir),L"%sVibeCoder-%s",temp,id))||
        FAILED(StringCchPrintfW(setup,ARRAYSIZE(setup),L"%s\\DesktopRuntime.exe",dir))||!CreateDirectoryW(dir,NULL))
        return error(L"Нет доступа к временной папке Windows."),FALSE;
    int result=download(setup);
    BOOL ok=FALSE;
    if(result==ERROR_SUCCESS){
        SHELLEXECUTEINFOW start={sizeof(start)};
        start.fMask=SEE_MASK_NOCLOSEPROCESS|SEE_MASK_FLAG_NO_UI;
        start.lpFile=setup;start.lpDirectory=dir;start.lpParameters=L"/install /norestart";start.nShow=SW_SHOWNORMAL;
        if(ShellExecuteExW(&start)&&start.hProcess){
            WaitForSingleObject(start.hProcess,INFINITE);
            DWORD code=0;
            ok=GetExitCodeProcess(start.hProcess,&code)&&code==0;
            if(code==3010)MessageBoxW(NULL,L"Для завершения установки перезагрузите Windows.",title,MB_OK);
            else if(!ok&&code!=1602)error(L"Установка .NET не завершена. Повторите запуск или установите .NET Desktop Runtime 10 x64 вручную.");
            CloseHandle(start.hProcess);
        }else if(GetLastError()!=ERROR_CANCELLED)error(L"Не удалось запустить установщик Microsoft.");
        DeleteFileW(setup);
    }else if(result==ERROR_CRC)error(L"Контрольная сумма установщика .NET не совпадает. Запуск отменён.");
    else if(result!=ERROR_CANCELLED)error(L"Не удалось загрузить .NET. Проверьте подключение или установите .NET Desktop Runtime 10 x64 вручную.");
    RemoveDirectoryW(dir);
    return ok;
}

static int required(void)
{
    TASKDIALOG_BUTTON buttons[]={{101,L"Скачать и установить"},{102,L"Проверить снова"}};
    TASKDIALOGCONFIG c={sizeof(c)};
    c.pszWindowTitle=title;c.dwFlags=TDF_ALLOW_DIALOG_CANCELLATION|TDF_SIZE_TO_CONTENT;
    c.pszMainIcon=TD_INFORMATION_ICON;c.dwCommonButtons=TDCBF_CANCEL_BUTTON;
    c.pszMainInstruction=L"Для запуска нужен .NET Desktop Runtime 10 x64";
    c.pszContent=L"VibeCoder не нашёл совместимую среду .NET. Можно скачать установщик с сайта Microsoft и запустить его. Windows может запросить права администратора.\n\nЕсли вы уже установили компонент, нажмите «Проверить снова».";
    c.cButtons=ARRAYSIZE(buttons);c.pButtons=buttons;c.nDefaultButton=101;
    int choice=IDCANCEL;
    if(FAILED(TaskDialogIndirect(&c,&choice,NULL,NULL)))return error(c.pszMainInstruction);
    if(choice==102)return 2;
    if(choice==101&&installRuntime())return 2;
    return 0;
}

static void HOSTFXR_CALLTYPE quiet(const wchar_t* text){OutputDebugStringW(text);}

int WINAPI wWinMain(HINSTANCE instance,HINSTANCE previous,PWSTR arguments,int show)
{
    SetDllDirectoryW(L"");
    wchar_t app[1024],exe[32768],fxr[32768];
    int argc=0;
    LPWSTR* argv=CommandLineToArgvW(GetCommandLineW(),&argc);
    if(!argv||!argc||!GetModuleFileNameW(NULL,exe,ARRAYSIZE(exe)))return 1;
    if(!prepare(app,ARRAYSIZE(app)))return error(L"Не удалось подготовить файлы VibeCoder. Проверьте доступ к локальному кэшу и свободное место.");
    argv[0]=app;
    for(;;){
        size_t length=ARRAYSIZE(fxr);
        HMODULE library=get_hostfxr_path(fxr,&length,NULL)==0?
            LoadLibraryExW(fxr,NULL,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32):NULL;
        if(library){
            hostfxr_initialize_for_dotnet_command_line_fn init=(hostfxr_initialize_for_dotnet_command_line_fn)GetProcAddress(library,"hostfxr_initialize_for_dotnet_command_line");
            hostfxr_run_app_fn run=(hostfxr_run_app_fn)GetProcAddress(library,"hostfxr_run_app");
            hostfxr_close_fn close=(hostfxr_close_fn)GetProcAddress(library,"hostfxr_close");
            hostfxr_set_error_writer_fn writer=(hostfxr_set_error_writer_fn)GetProcAddress(library,"hostfxr_set_error_writer");
            if(init&&run&&close&&writer){
                // ...\dotnet\host\fxr\<version>\hostfxr.dll
                for(int i=0;i<4;i++){wchar_t* sep=wcsrchr(fxr,L'\\');if(!sep)return 1;*sep=0;}
                struct hostfxr_initialize_parameters params={sizeof(params),exe,fxr};
                hostfxr_handle context=NULL;
                hostfxr_error_writer_fn before=writer(quiet);
                int rc=init(argc,(const wchar_t**)argv,&params,&context);
                writer(before);
                if(rc==0&&context){
                    int result=run(context);
                    close(context);
                    return result;
                }
                if(context)close(context);
                if((unsigned)rc!=0x80008096u&&(unsigned)rc!=0x8000809cu){
                    wchar_t text[256];
                    StringCchPrintfW(text,ARRAYSIZE(text),L"Ошибка запуска среды .NET (0x%08X). Проверьте конфигурацию приложения.",rc);
                    return error(text);
                }
            }
            FreeLibrary(library);
        }
        HRESULT com=CoInitializeEx(NULL,COINIT_APARTMENTTHREADED);
        int next=required();
        if(SUCCEEDED(com))CoUninitialize();
        if(next!=2)return next;
    }
}
