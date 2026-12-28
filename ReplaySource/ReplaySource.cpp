#include "UT4.h"
#include <cwchar>
#include <new>
#include <string>

namespace {
void Log(const wchar_t* text) {
    if (auto* output = FGenericPlatformOutputDevices::GetLog()) output->Log(text);
}

bool IsId(const std::wstring& id) {
    return id.size() == 32 && id.find_first_not_of(L"0123456789ABCDEFabcdef") == std::wstring::npos;
}

bool IsLoopback(const std::wstring& url) {
    const std::wstring prefix = L"127.0.0.1:";
    if (url.compare(0, prefix.size(), prefix) != 0) return false;
    const size_t slash = url.find(L'/', prefix.size());
    if (slash == std::wstring::npos || slash > prefix.size() + 5 || url.back() != L'/') return false;
    unsigned port = 0;
    for (size_t i = prefix.size(); i < slash; ++i) {
        if (url[i] < L'0' || url[i] > L'9') return false;
        port = port * 10 + (url[i] - L'0');
    }
    return port >= 1024 && port <= 65535 &&
        (slash + 1 == url.size() || IsId(url.substr(slash + 1, url.size() - slash - 2)));
}

// UT4 may include an account ID in its requests. A pasted command may only
// select a loopback listener or a server the player has explicitly configured.
std::wstring Resolve(std::wstring server) {
    if (server.empty() || server.size() > 80) return {};
    if (server.find(L':') != std::wstring::npos) {
        if (server.back() != L'/') server += L'/';
        if (IsLoopback(server)) return L"http://" + server;
        return {};
    }
    if (server.find_first_not_of(L"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-") != std::wstring::npos)
        return {};
    FString address;
    if (!GConfig->GetString(L"ReplaySource.Servers", server.c_str(), address, GEngineIni)) return {};
    std::wstring url(address.c_str());
    if (url.compare(0, 8, L"https://") || url.size() <= 8 || url[8] == L'/' ||
        url.find_first_of(L"\\@?# \r\n\t") != std::wstring::npos) return {};
    if (url.back() != L'/') url += L'/';
    return url;
}

// The HTTP streamer snapshots its URL when demoplay creates the driver.
// Restore both settings on every return, including an unsuccessful Exec.
class ScopedSetting {
    const wchar_t* section;
    const wchar_t* key;
    FString previous;
    bool existed, changed;
public:
    ScopedSetting(const wchar_t* group, const wchar_t* name, const wchar_t* value)
        : section(group), key(name) {
        existed = GConfig->GetString(section, key, previous, GEngineIni);
        changed = !existed || wcscmp(value, previous.c_str()) != 0;
        if (changed) GConfig->SetString(section, key, value, GEngineIni);
    }
    ~ScopedSetting() {
        if (!changed) return;
        if (existed) GConfig->SetString(section, key, previous.c_str(), GEngineIni);
        else GConfig->RemoveKey(section, key, GEngineIni);
    }
};

bool Execute(UWorld* world, const wchar_t* line, FOutputDevice& out) {
    if (_wcsnicmp(line, L"demofrom", 8) || (line[8] && line[8] != L' ')) return false;
    const std::wstring args(line + 8);
    const size_t start = args.find_first_not_of(L' ');
    const size_t space = args.find(L' ', start);
    const size_t next = args.find_first_not_of(L' ', space);
    if (next != std::wstring::npos && world && GConfig) {
        const auto url = Resolve(args.substr(start, space - start));
        const auto id = args.substr(next, args.find_last_not_of(L' ') - next + 1);
        if (!url.empty() && IsId(id)) {
            const auto command = L"demoplay " + id;
            ScopedSetting factory(L"NetworkReplayStreaming", L"DefaultFactoryName", L"HttpNetworkReplayStreaming");
            ScopedSetting address(L"HttpNetworkReplayStreaming", L"ServerURL", url.c_str());
            if (!world->Exec(world, command.c_str(), out)) out.Log(L"UT4 could not start the replay.");
            return true;
        }
    }
    out.Log(L"Usage: demofrom <127.0.0.1:port or configured server name> <replay ID>");
    return true;
}

class Module final : public IModuleInterface {
    alignas(FStaticSelfRegisteringExec) unsigned char storage[sizeof(FStaticSelfRegisteringExec)];
    FStaticSelfRegisteringExec* handler = nullptr;
public:
    void StartupModule() override {
        if (FEngineVersion::Current().GetChangelist() != 3525360) {
            Log(L"ReplaySource: unsupported game version.");
            return;
        }
        handler = new (storage) FStaticSelfRegisteringExec(Execute);
        Log(L"ReplaySource: demofrom is available.");
    }
    void ShutdownModule() override {
        if (handler) handler->FStaticSelfRegisteringExec::~FStaticSelfRegisteringExec();
        handler = nullptr;
    }
};
}

extern "C" __declspec(dllexport) IModuleInterface* InitializeModule() {
    return new Module;
}
