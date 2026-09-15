using Microsoft.JSInterop;

namespace DeckBuilder.Web.Services;

/// <summary>Key/value persistence in the browser (IndexedDB through wwwroot/js/app.js), with a no-op fallback.</summary>
public interface IAppStorage
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    Task RemoveAsync(string key);
    Task ClearAsync();
}

public sealed class JsAppStorage : IAppStorage, IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private IJSObjectReference? _module;

    public JsAppStorage(IJSRuntime js)
    {
        _js = js;
    }

    private async Task<IJSObjectReference> ModuleAsync()
        => _module ??= await _js.InvokeAsync<IJSObjectReference>("import", "./js/app.js");

    public async Task<string?> GetAsync(string key)
    {
        try
        {
            var module = await ModuleAsync();
            return await module.InvokeAsync<string?>("storageGet", key);
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async Task SetAsync(string key, string value)
    {
        try
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("storageSet", key, value);
        }
        catch (JSException)
        {
            // Private mode or blocked storage: the app still works for the session.
        }
    }

    public async Task RemoveAsync(string key)
    {
        try
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("storageRemove", key);
        }
        catch (JSException)
        {
        }
    }

    public async Task ClearAsync()
    {
        try
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("storageClear");
        }
        catch (JSException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null) await _module.DisposeAsync();
    }
}

/// <summary>Small JS helpers: clipboard, theme preference, online state.</summary>
public sealed class BrowserServices : IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private IJSObjectReference? _module;

    public BrowserServices(IJSRuntime js)
    {
        _js = js;
    }

    private async Task<IJSObjectReference> ModuleAsync()
        => _module ??= await _js.InvokeAsync<IJSObjectReference>("import", "./js/app.js");

    public async Task<bool> CopyTextAsync(string text)
    {
        try
        {
            var module = await ModuleAsync();
            return await module.InvokeAsync<bool>("copyText", text);
        }
        catch (JSException)
        {
            return false;
        }
    }

    public async Task<string?> GetThemeAsync()
    {
        try
        {
            var module = await ModuleAsync();
            return await module.InvokeAsync<string?>("getTheme");
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async Task SetThemeAsync(string theme)
    {
        try
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("setTheme", theme);
        }
        catch (JSException)
        {
        }
    }

    public async Task<bool> IsOnlineAsync()
    {
        try
        {
            var module = await ModuleAsync();
            return await module.InvokeAsync<bool>("isOnline");
        }
        catch (JSException)
        {
            return true;
        }
    }

    /// <summary>Milliseconds since navigation start (diagnostics).</summary>
    public async Task<double> NowAsync()
    {
        try
        {
            return await _js.InvokeAsync<double>("eval", "performance.now()");
        }
        catch (JSException)
        {
            return -1;
        }
    }

    /// <summary>Opens the sign-in flow in a popup; returns "ok", "closed" or "blocked".</summary>
    public async Task<string> OpenLoginPopupAsync(string url)
    {
        try
        {
            var module = await ModuleAsync();
            return await module.InvokeAsync<string>("openLoginPopup", url);
        }
        catch (JSException)
        {
            return "blocked";
        }
    }

    public async Task PruneDataCacheAsync(string keepVersion)
    {
        try
        {
            var module = await ModuleAsync();
            await module.InvokeVoidAsync("pruneDataCache", keepVersion);
        }
        catch (JSException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null) await _module.DisposeAsync();
    }
}
