#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <string>

static bool IsOfflineLaunch()
{
    int count = 0;
    LPWSTR* args = CommandLineToArgvW(GetCommandLineW(), &count);
    if (args == nullptr) return false;
    bool offline = false;
    for (int i = 1; i < count; ++i)
        if (lstrcmpiW(args[i], L"-scofflineonly") == 0) { offline = true; break; }
    LocalFree(args);
    return offline;
}

static std::wstring ReadRendererPath(const std::wstring& config)
{
    HANDLE file = CreateFileW(config.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return {};
    char raw[4096];
    DWORD count = 0;
    bool ok = ReadFile(file, raw, sizeof(raw), &count, nullptr) != FALSE;
    CloseHandle(file);
    if (!ok || count == 0 || count == sizeof(raw)) return {};
    int skip = count >= 3 && static_cast<unsigned char>(raw[0]) == 0xef &&
        static_cast<unsigned char>(raw[1]) == 0xbb && static_cast<unsigned char>(raw[2]) == 0xbf ? 3 : 0;
    wchar_t path[4096];
    int length = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, raw + skip, count - skip, path, ARRAYSIZE(path));
    if (length <= 0) return {};
    while (length > 0 && (path[length - 1] == L'\r' || path[length - 1] == L'\n' || path[length - 1] == L' ')) --length;
    return std::wstring(path, length);
}

static DWORD WINAPI Prewarm(LPVOID)
{
    if (!IsOfflineLaunch()) return 0;
    wchar_t filename[4096], appData[4096];
    DWORD length = GetModuleFileNameW(nullptr, filename, ARRAYSIZE(filename));
    DWORD appLength = GetEnvironmentVariableW(L"LOCALAPPDATA", appData, ARRAYSIZE(appData));
    if (!length || length >= ARRAYSIZE(filename) || !appLength || appLength >= ARRAYSIZE(appData)) return 0;
    std::wstring game(filename, length);
    size_t end = game.find_last_of(L"\\/");
    if (end == std::wstring::npos || lstrcmpiW(game.c_str() + end + 1, L"GTA5.exe") != 0) return 0;
    game.resize(end);
    std::wstring renderer = ReadRendererPath(game + L"\\scripts\\GtaModel3LiveMap.path");
    for (wchar_t& character : renderer) if (character == L'/') character = L'\\';
    size_t rendererEnd = renderer.find_last_of(L"\\/");
    if (renderer.empty() || rendererEnd == std::wstring::npos || GetFileAttributesW(renderer.c_str()) == INVALID_FILE_ATTRIBUTES) return 0;
    std::wstring folder(appData, appLength);
    folder += L"\\GtaDouyinPhone";
    CreateDirectoryW(folder.c_str(), nullptr);
    std::wstring log = folder + L"\\live-map.log";
    std::wstring workingDirectory = renderer.substr(0, rendererEnd);
    std::wstring command = L"\"" + renderer + L"\" --dashboard-startup \"" + game + L"\" " +
        std::to_wstring(GetCurrentProcessId()) + L" \"" + log + L"\"";
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESHOWWINDOW;
    startup.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION pi{};
    if (CreateProcessW(renderer.c_str(), &command[0], nullptr, nullptr, FALSE, CREATE_NO_WINDOW | BELOW_NORMAL_PRIORITY_CLASS,
                       nullptr, workingDirectory.c_str(), &startup, &pi))
    {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE library, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(library);
        HANDLE task = CreateThread(nullptr, 0, Prewarm, nullptr, 0, nullptr);
        if (task != nullptr) CloseHandle(task);
    }
    return TRUE;
}
