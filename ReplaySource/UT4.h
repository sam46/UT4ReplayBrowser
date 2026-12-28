#pragma once

// Narrow declarations of the public UE4 module, console and configuration APIs
// exported by UT4 Win64 3525360. No engine source or SDK is needed to link.
#ifndef UE_IMPORT
#define UE_IMPORT __declspec(dllimport)
#endif
class IModuleInterface {
public:
    virtual ~IModuleInterface() = default;
    virtual void StartupModule() {}
    virtual void PreUnloadCallback() {}
    virtual void PostLoadCallback() {}
    virtual void ShutdownModule() {}
    virtual bool SupportsDynamicReloading() { return false; }
    virtual bool SupportsAutomaticShutdown() { return true; }
    virtual bool IsGameModule() const { return false; }
};
class FEngineVersionBase {
public:
    UE_IMPORT unsigned GetChangelist() const;
};
class FEngineVersion : public FEngineVersionBase {
public:
    UE_IMPORT static const FEngineVersion& Current();
};
class FOutputDevice {
public:
    UE_IMPORT void Log(const wchar_t*);
};
class FGenericPlatformOutputDevices {
public:
    UE_IMPORT static FOutputDevice* GetLog();
};
class UWorld {
public:
    UE_IMPORT bool Exec(UWorld*, const wchar_t*, FOutputDevice&);
};
class FStaticSelfRegisteringExec {
    using Handler = bool (*)(UWorld*, const wchar_t*, FOutputDevice&);
    Handler callback;
public:
    UE_IMPORT explicit FStaticSelfRegisteringExec(Handler);
    UE_IMPORT virtual ~FStaticSelfRegisteringExec();
    UE_IMPORT virtual bool Exec(UWorld*, const wchar_t*, FOutputDevice&);
};
class FString {
    friend class FConfigCacheIni;
    wchar_t* data;
    int count, capacity;
public:
    UE_IMPORT FString();
    UE_IMPORT ~FString();
    FString(const FString&) = delete;
    const wchar_t* c_str() const { return count ? data : L""; }
};
static_assert(sizeof(FString) == 16 && sizeof(FStaticSelfRegisteringExec) == 16, "UT4 Win64 only");
class FConfigCacheIni {
public:
    UE_IMPORT bool GetString(const wchar_t*, const wchar_t*, FString&, const FString&);
    UE_IMPORT void SetString(const wchar_t*, const wchar_t*, const wchar_t*, const FString&);
    UE_IMPORT bool RemoveKey(const wchar_t*, const wchar_t*, const FString&);
};
extern UE_IMPORT FConfigCacheIni* GConfig;
extern UE_IMPORT FString GEngineIni;
