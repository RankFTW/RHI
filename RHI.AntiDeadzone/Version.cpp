// Derived from RicardoMercy's Anti-Deadzone Manager (MIT, see LICENSE).
#include "Controller.h"

DWORD WINAPI WatchGamepads(LPVOID data);


typedef BOOL  (WINAPI *PFN_GetFileVersionInfoA)(LPCSTR, DWORD, DWORD, LPVOID);
typedef BOOL  (WINAPI *PFN_GetFileVersionInfoByHandle)(DWORD, HANDLE, LPVOID*, PUINT);
typedef BOOL  (WINAPI *PFN_GetFileVersionInfoExA)(DWORD, LPCSTR, DWORD, DWORD, LPVOID);
typedef BOOL  (WINAPI *PFN_GetFileVersionInfoExW)(DWORD, LPCWSTR, DWORD, DWORD, LPVOID);
typedef DWORD (WINAPI *PFN_GetFileVersionInfoSizeA)(LPCSTR, LPDWORD);
typedef DWORD (WINAPI *PFN_GetFileVersionInfoSizeExA)(DWORD, LPCSTR, LPDWORD);
typedef DWORD (WINAPI *PFN_GetFileVersionInfoSizeExW)(DWORD, LPCWSTR, LPDWORD);
typedef DWORD (WINAPI *PFN_GetFileVersionInfoSizeW)(LPCWSTR, LPDWORD);
typedef BOOL  (WINAPI *PFN_GetFileVersionInfoW)(LPCWSTR, DWORD, DWORD, LPVOID);
typedef DWORD (WINAPI *PFN_VerFindFileA)(DWORD, LPCSTR, LPCSTR, LPCSTR, LPSTR, PUINT, LPSTR, PUINT);
typedef DWORD (WINAPI *PFN_VerFindFileW)(DWORD, LPCWSTR, LPCWSTR, LPCWSTR, LPWSTR, PUINT, LPWSTR, PUINT);
typedef DWORD (WINAPI *PFN_VerInstallFileA)(DWORD, LPCSTR, LPCSTR, LPCSTR, LPCSTR, LPCSTR, LPSTR, PUINT);
typedef DWORD (WINAPI *PFN_VerInstallFileW)(DWORD, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR, LPWSTR, PUINT);
typedef BOOL  (WINAPI *PFN_VerQueryValueA)(LPCVOID, LPCSTR, LPVOID*, PUINT);
typedef BOOL  (WINAPI *PFN_VerQueryValueW)(LPCVOID, LPCWSTR, LPVOID*, PUINT);

static INIT_ONCE g_verInit = INIT_ONCE_STATIC_INIT;
static HMODULE   g_realVer = NULL;

static PFN_GetFileVersionInfoA        g_pGFVIA  = NULL;
static PFN_GetFileVersionInfoByHandle g_pGFVIBH = NULL;
static PFN_GetFileVersionInfoExA      g_pGFVIExA = NULL;
static PFN_GetFileVersionInfoExW      g_pGFVIExW = NULL;
static PFN_GetFileVersionInfoSizeA    g_pGFVISA = NULL;
static PFN_GetFileVersionInfoSizeExA  g_pGFVISExA = NULL;
static PFN_GetFileVersionInfoSizeExW  g_pGFVISExW = NULL;
static PFN_GetFileVersionInfoSizeW    g_pGFVISW = NULL;
static PFN_GetFileVersionInfoW        g_pGFVIW  = NULL;
static PFN_VerFindFileA               g_pVFFA   = NULL;
static PFN_VerFindFileW               g_pVFFW   = NULL;
static PFN_VerInstallFileA            g_pVIFA   = NULL;
static PFN_VerInstallFileW            g_pVIFW   = NULL;
static PFN_VerQueryValueA             g_pVQVA   = NULL;
static PFN_VerQueryValueW             g_pVQVW   = NULL;


static BOOL CALLBACK LoadRealVersion(PINIT_ONCE, PVOID, PVOID*) {
    g_realVer = adz::SystemDll(L"version.dll");
    if (g_realVer) {
        g_pGFVIA    = (PFN_GetFileVersionInfoA)GetProcAddress(g_realVer, "GetFileVersionInfoA");
        g_pGFVIBH   = (PFN_GetFileVersionInfoByHandle)GetProcAddress(g_realVer, "GetFileVersionInfoByHandle");
        g_pGFVIExA  = (PFN_GetFileVersionInfoExA)GetProcAddress(g_realVer, "GetFileVersionInfoExA");
        g_pGFVIExW  = (PFN_GetFileVersionInfoExW)GetProcAddress(g_realVer, "GetFileVersionInfoExW");
        g_pGFVISA   = (PFN_GetFileVersionInfoSizeA)GetProcAddress(g_realVer, "GetFileVersionInfoSizeA");
        g_pGFVISExA = (PFN_GetFileVersionInfoSizeExA)GetProcAddress(g_realVer, "GetFileVersionInfoSizeExA");
        g_pGFVISExW = (PFN_GetFileVersionInfoSizeExW)GetProcAddress(g_realVer, "GetFileVersionInfoSizeExW");
        g_pGFVISW   = (PFN_GetFileVersionInfoSizeW)GetProcAddress(g_realVer, "GetFileVersionInfoSizeW");
        g_pGFVIW    = (PFN_GetFileVersionInfoW)GetProcAddress(g_realVer, "GetFileVersionInfoW");
        g_pVFFA     = (PFN_VerFindFileA)GetProcAddress(g_realVer, "VerFindFileA");
        g_pVFFW     = (PFN_VerFindFileW)GetProcAddress(g_realVer, "VerFindFileW");
        g_pVIFA     = (PFN_VerInstallFileA)GetProcAddress(g_realVer, "VerInstallFileA");
        g_pVIFW     = (PFN_VerInstallFileW)GetProcAddress(g_realVer, "VerInstallFileW");
        g_pVQVA     = (PFN_VerQueryValueA)GetProcAddress(g_realVer, "VerQueryValueA");
        g_pVQVW     = (PFN_VerQueryValueW)GetProcAddress(g_realVer, "VerQueryValueW");
    }
    return TRUE;
}

static void EnsureVersion() {
    InitOnceExecuteOnce(&g_verInit, LoadRealVersion, NULL, NULL);
}

extern "C" {

BOOL WINAPI GetFileVersionInfoA(LPCSTR a, DWORD b, DWORD c, LPVOID d) {
    EnsureVersion(); return g_pGFVIA ? g_pGFVIA(a, b, c, d) : FALSE;
}
BOOL WINAPI GetFileVersionInfoByHandle(DWORD a, HANDLE b, LPVOID* c, PUINT d) {
    EnsureVersion(); return g_pGFVIBH ? g_pGFVIBH(a, b, c, d) : FALSE;
}
BOOL WINAPI GetFileVersionInfoExA(DWORD a, LPCSTR b, DWORD c, DWORD d, LPVOID e) {
    EnsureVersion(); return g_pGFVIExA ? g_pGFVIExA(a, b, c, d, e) : FALSE;
}
BOOL WINAPI GetFileVersionInfoExW(DWORD a, LPCWSTR b, DWORD c, DWORD d, LPVOID e) {
    EnsureVersion(); return g_pGFVIExW ? g_pGFVIExW(a, b, c, d, e) : FALSE;
}
DWORD WINAPI GetFileVersionInfoSizeA(LPCSTR a, LPDWORD b) {
    EnsureVersion(); return g_pGFVISA ? g_pGFVISA(a, b) : 0;
}
DWORD WINAPI GetFileVersionInfoSizeExA(DWORD a, LPCSTR b, LPDWORD c) {
    EnsureVersion(); return g_pGFVISExA ? g_pGFVISExA(a, b, c) : 0;
}
DWORD WINAPI GetFileVersionInfoSizeExW(DWORD a, LPCWSTR b, LPDWORD c) {
    EnsureVersion(); return g_pGFVISExW ? g_pGFVISExW(a, b, c) : 0;
}
DWORD WINAPI GetFileVersionInfoSizeW(LPCWSTR a, LPDWORD b) {
    EnsureVersion(); return g_pGFVISW ? g_pGFVISW(a, b) : 0;
}
BOOL WINAPI GetFileVersionInfoW(LPCWSTR a, DWORD b, DWORD c, LPVOID d) {
    EnsureVersion(); return g_pGFVIW ? g_pGFVIW(a, b, c, d) : FALSE;
}
DWORD WINAPI VerFindFileA(DWORD a, LPCSTR b, LPCSTR c, LPCSTR d, LPSTR e, PUINT f, LPSTR g, PUINT h) {
    EnsureVersion(); return g_pVFFA ? g_pVFFA(a, b, c, d, e, f, g, h) : 0;
}
DWORD WINAPI VerFindFileW(DWORD a, LPCWSTR b, LPCWSTR c, LPCWSTR d, LPWSTR e, PUINT f, LPWSTR g, PUINT h) {
    EnsureVersion(); return g_pVFFW ? g_pVFFW(a, b, c, d, e, f, g, h) : 0;
}
DWORD WINAPI VerInstallFileA(DWORD a, LPCSTR b, LPCSTR c, LPCSTR d, LPCSTR e, LPCSTR f, LPSTR g, PUINT h) {
    EnsureVersion(); return g_pVIFA ? g_pVIFA(a, b, c, d, e, f, g, h) : 0;
}
DWORD WINAPI VerInstallFileW(DWORD a, LPCWSTR b, LPCWSTR c, LPCWSTR d, LPCWSTR e, LPCWSTR f, LPWSTR g, PUINT h) {
    EnsureVersion(); return g_pVIFW ? g_pVIFW(a, b, c, d, e, f, g, h) : 0;
}
BOOL WINAPI VerQueryValueA(LPCVOID a, LPCSTR b, LPVOID* c, PUINT d) {
    EnsureVersion(); return g_pVQVA ? g_pVQVA(a, b, c, d) : FALSE;
}
BOOL WINAPI VerQueryValueW(LPCVOID a, LPCWSTR b, LPVOID* c, PUINT d) {
    EnsureVersion(); return g_pVQVW ? g_pVQVW(a, b, c, d) : FALSE;
}

} // extern "C"


BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) adz::StartWorker(module, WatchGamepads);
    return TRUE;
}
