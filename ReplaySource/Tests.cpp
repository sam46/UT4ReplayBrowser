// Exercise the real console handler with a stand-in for the game's config
// cache and command dispatcher. No game process or network calls are needed.
#define UE_IMPORT
#include "ReplaySource.cpp"
#include <map>
#include <iostream>

using Text = std::wstring;
static std::map<Text, Text> settings;
static Text played, endpoint, factory;
static bool success;
static FConfigCacheIni cache;
FConfigCacheIni* GConfig = &cache;
FString GEngineIni;

FString::FString() : data(nullptr), count(0), capacity(0) {}
FString::~FString() { delete[] data; }
bool FConfigCacheIni::GetString(const wchar_t* section, const wchar_t* key, FString& out, const FString&) {
    auto it = settings.find(Text(section) + key);
    if (it == settings.end()) return false;
    // Use independent storage because the setting may be replaced immediately.
    out.capacity = out.count = static_cast<int>(it->second.size()) + 1;
    delete[] out.data;
    out.data = new wchar_t[out.count];
    wcscpy_s(out.data, out.count, it->second.c_str());
    return true;
}
void FConfigCacheIni::SetString(const wchar_t* section, const wchar_t* key, const wchar_t* value, const FString&) {
    settings[Text(section) + key] = value;
}
bool FConfigCacheIni::RemoveKey(const wchar_t* section, const wchar_t* key, const FString&) {
    return settings.erase(Text(section) + key) > 0;
}
bool UWorld::Exec(UWorld*, const wchar_t* command, FOutputDevice&) {
    played = command;
    endpoint = settings.at(L"HttpNetworkReplayStreamingServerURL");
    factory = settings.at(L"NetworkReplayStreamingDefaultFactoryName");
    return success;
}
void FOutputDevice::Log(const wchar_t*) {}
FOutputDevice* FGenericPlatformOutputDevices::GetLog() { return nullptr; }
const FEngineVersion& FEngineVersion::Current() { static FEngineVersion v; return v; }
unsigned FEngineVersionBase::GetChangelist() const { return 3525360; }
FStaticSelfRegisteringExec::FStaticSelfRegisteringExec(Handler fn) : callback(fn) {}
FStaticSelfRegisteringExec::~FStaticSelfRegisteringExec() {}
bool FStaticSelfRegisteringExec::Exec(UWorld* world, const wchar_t* cmd, FOutputDevice& out) {
    return callback(world, cmd, out);
}

int main() {
    UWorld world;
    FOutputDevice output;
    const Text id(32, L'a');
    const Text local = L"127.0.0.1:54321/" + Text(32, L'b') + L"/";
    auto check = [&](Text input, Text expected, bool handled = true) {
        auto before = settings;
        played.clear();
        if (Execute(&world, input.c_str(), output) != handled || settings != before) return false;
        if (expected.empty()) return played.empty();
        return played == L"demoplay " + id && endpoint == expected && factory == L"HttpNetworkReplayStreaming";
    };
    if (!check(L"demoplay " + id, L"", false) || !check(L"demofrom", L"") ||
        !check(L"demofrom " + local + L" " + id, L"http://" + local)) return 1;
    settings[L"HttpNetworkReplayStreamingServerURL"] = L"https://default.example/";
    settings[L"NetworkReplayStreamingDefaultFactoryName"] = L"Custom";
    settings[L"ReplaySource.Serversleague"] = L"https://league.example/api";
    success = true;
    if (!check(L"DEMOFROM  league  " + id, L"https://league.example/api/") ||
        !check(L"demofrom 127.0.0.1:54321 " + id, L"http://127.0.0.1:54321/")) return 2;
    for (auto host : {L"unknown", L"host:1234", L"127.0.0.1:0", L"127.0.0.1:65536", L"127.0.0.1:1234/../",
                      L"127.0.0.1:1234@other", L"127.0.0.1:1234/?url=bad", L"127.0.0.1.evil:7777"})
        if (!check(Text(L"demofrom ") + host + L" " + id, L"")) return 3;
    if (!check(L"demofrom league " + id + L" extra", L"") || !check(L"demofrom league bad|quit", L"")) return 4;
    std::cout << "ReplaySource command parsing, server selection and settings restoration passed.\n";
}
