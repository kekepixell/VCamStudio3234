// VCamHelper.exe - instala/desinstala el origen COM y crea la cámara virtual (Hito 1)
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shlobj.h>
#include <sddl.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfvirtualcamera.h>
#include <string>
#include <cstdio>
#include <cstring>

#define VCAM_CLSID_STRING L"{7B3E5A10-8C2D-4F6B-9A41-2D5E6C7F8A90}"
#define VCAM_NAME L"VCam Studio"
#define VCAM_DLL L"VCamSource.dll"
static const wchar_t* kClsidKey = L"SOFTWARE\\Classes\\CLSID\\" VCAM_CLSID_STRING;

static std::wstring InstallDir()
{
    PWSTR p = nullptr;
    std::wstring s;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_ProgramFiles, 0, nullptr, &p))) { s = p; CoTaskMemFree(p); }
    return s + L"\\VCamStudio";
}

static std::wstring ExeDir()
{
    wchar_t buf[MAX_PATH]; GetModuleFileNameW(nullptr, buf, MAX_PATH);
    std::wstring s = buf; return s.substr(0, s.find_last_of(L'\\'));
}

static bool SetRegString(HKEY root, const std::wstring& key, const wchar_t* name, const std::wstring& val)
{
    HKEY k;
    if (RegCreateKeyExW(root, key.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &k, nullptr) != ERROR_SUCCESS) return false;
    LONG r = RegSetValueExW(k, name, 0, REG_SZ, (const BYTE*)val.c_str(), (DWORD)((val.size() + 1) * sizeof(wchar_t)));
    RegCloseKey(k);
    return r == ERROR_SUCCESS;
}

static void MakeLogDir()
{
    const wchar_t* dir = L"C:\\ProgramData\\VCamStudio";
    PSECURITY_DESCRIPTOR sd = nullptr;
    // Todos pueden leer/escribir: el DLL lo carga FrameServer (LocalService) y necesita escribir el registro de depuración
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(L"D:(A;OICI;GA;;;WD)", SDDL_REVISION_1, &sd, nullptr)) {
        SECURITY_ATTRIBUTES sa = { sizeof(sa), sd, FALSE };
        CreateDirectoryW(dir, &sa);
        SetFileSecurityW(dir, DACL_SECURITY_INFORMATION, sd);
        LocalFree(sd);
    } else {
        CreateDirectoryW(dir, nullptr);
    }
}

static bool DoInstall()
{
    MakeLogDir();
    std::wstring dir = InstallDir();
    CreateDirectoryW(dir.c_str(), nullptr);
    std::wstring src = ExeDir() + L"\\" VCAM_DLL;
    std::wstring dst = dir + L"\\" VCAM_DLL;

    if (GetFileAttributesW(src.c_str()) == INVALID_FILE_ATTRIBUTES) {
        wprintf(L"ERROR: no encuentro %s junto al programa.\n", src.c_str());
        return false;
    }
    // Si Frame Server tiene el DLL cargado, la copia fallaría: se detiene el servicio (se reinicia solo al usar una cámara)
    _wsystem(L"net stop FrameServer >nul 2>&1");
    if (!CopyFileW(src.c_str(), dst.c_str(), FALSE)) {
        wprintf(L"ERROR copiando el DLL a %s (codigo %lu)\n", dst.c_str(), GetLastError());
        return false;
    }
    std::wstring key = kClsidKey;
    if (!SetRegString(HKEY_LOCAL_MACHINE, key, nullptr, L"VCam Studio Source") ||
        !SetRegString(HKEY_LOCAL_MACHINE, key + L"\\InprocServer32", nullptr, dst) ||
        !SetRegString(HKEY_LOCAL_MACHINE, key + L"\\InprocServer32", L"ThreadingModel", L"Both")) {
        wprintf(L"ERROR escribiendo el registro de COM.\n");
        return false;
    }
    wprintf(L"Instalado en %s\n", dst.c_str());
    return true;
}

static bool DoUninstall()
{
    _wsystem(L"net stop FrameServer >nul 2>&1");
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, kClsidKey);
    std::wstring dir = InstallDir();
    DeleteFileW((dir + L"\\" VCAM_DLL).c_str());
    RemoveDirectoryW(dir.c_str());
    wprintf(L"Desinstalado.\n");
    return true;
}

static int DoRun()
{
    HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(hr)) { wprintf(L"CoInitializeEx fallo: 0x%08lX\n", hr); return 1; }
    hr = MFStartup(MF_VERSION);
    if (FAILED(hr)) { wprintf(L"MFStartup fallo: 0x%08lX\n", hr); return 1; }

    IMFVirtualCamera* vcam = nullptr;
    hr = MFCreateVirtualCamera(MFVirtualCameraType_SoftwareCameraSource,
                               MFVirtualCameraLifetime_Session,
                               MFVirtualCameraAccess_CurrentUser,
                               VCAM_NAME, VCAM_CLSID_STRING, nullptr, 0, &vcam);
    wprintf(L"MFCreateVirtualCamera -> 0x%08lX\n", hr);
    if (FAILED(hr)) { MFShutdown(); return 2; }

    hr = vcam->Start(nullptr);
    wprintf(L"IMFVirtualCamera::Start -> 0x%08lX\n", hr);
    if (FAILED(hr)) { vcam->Release(); MFShutdown(); return 3; }

    wprintf(L"\nCamara virtual \"%s\" ACTIVA. Abre Chrome (por ejemplo webcamtests.com) y elige \"%s\".\n", VCAM_NAME, VCAM_NAME);
    wprintf(L"Deberias ver barras de colores con una barra blanca que se desplaza.\n");
    wprintf(L"Pulsa ENTER aqui para apagar la camara.\n");
    getchar();

    vcam->Remove();
    vcam->Release();
    MFShutdown();
    CoUninitialize();
    return 0;
}


// Modo "serve <pidPadre>": crea la camara y la mantiene viva hasta que la aplicacion se cierre
// o escriba una linea en la entrada estandar. Emite lineas "STATUS:..." para que la app sepa el resultado.
static HANDLE g_quitEvent = nullptr;
static DWORD WINAPI StdinWatcher(LPVOID)
{
    char buf[64];
    while (fgets(buf, sizeof(buf), stdin)) { if (strncmp(buf, "quit", 4) == 0) break; }
    SetEvent(g_quitEvent);
    return 0;
}

static int DoServe(DWORD parentPid)
{
    setvbuf(stdout, nullptr, _IONBF, 0);
    HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(hr)) { printf("STATUS:FAIL CoInitializeEx 0x%08lX\n", (unsigned long)hr); return 1; }
    hr = MFStartup(MF_VERSION);
    if (FAILED(hr)) { printf("STATUS:FAIL MFStartup 0x%08lX\n", (unsigned long)hr); return 1; }

    IMFVirtualCamera* vcam = nullptr;
    hr = MFCreateVirtualCamera(MFVirtualCameraType_SoftwareCameraSource,
                               MFVirtualCameraLifetime_Session,
                               MFVirtualCameraAccess_CurrentUser,
                               VCAM_NAME, VCAM_CLSID_STRING, nullptr, 0, &vcam);
    if (FAILED(hr)) { printf("STATUS:FAIL MFCreateVirtualCamera 0x%08lX\n", (unsigned long)hr); return 2; }
    hr = vcam->Start(nullptr);
    if (FAILED(hr)) { printf("STATUS:FAIL Start 0x%08lX\n", (unsigned long)hr); vcam->Release(); return 3; }
    printf("STATUS:OK\n");

    g_quitEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    HANDLE hThread = CreateThread(nullptr, 0, StdinWatcher, nullptr, 0, nullptr);
    HANDLE hParent = parentPid ? OpenProcess(SYNCHRONIZE, FALSE, parentPid) : nullptr;
    HANDLE waits[2] = { g_quitEvent, hParent };
    WaitForMultipleObjects(hParent ? 2 : 1, waits, FALSE, INFINITE);

    vcam->Remove();
    vcam->Release();
    MFShutdown();
    CoUninitialize();
    if (hParent) CloseHandle(hParent);
    if (hThread) CloseHandle(hThread);
    return 0;
}

int wmain(int argc, wchar_t** argv)
{
    std::wstring cmd = argc > 1 ? argv[1] : L"";
    int rc = 0;
    if (cmd == L"install")        rc = DoInstall() ? 0 : 1;
    else if (cmd == L"uninstall") rc = DoUninstall() ? 0 : 1;
    else if (cmd == L"run")       rc = DoRun();
    else if (cmd == L"serve")     return DoServe(argc > 2 ? (DWORD)_wtoi(argv[2]) : 0);
    else {
        // Sin argumentos: instala y arranca la camara
        wprintf(L"VCam Studio - Hito 1 (patron de prueba)\n\n");
        if (!DoInstall()) rc = 1; else rc = DoRun();
    }
    if (rc != 0 || cmd.empty()) { wprintf(L"\nCodigo de salida: %d. Pulsa ENTER para cerrar.\n", rc); getchar(); }
    return rc;
}
