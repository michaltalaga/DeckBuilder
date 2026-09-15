using DeckBuilder.Web.Services;
using Microsoft.AspNetCore.Components;

namespace DeckBuilder.Web.Components;

/// <summary>Base for components that re-render whenever the app state changes.</summary>
public abstract class StateComponent : ComponentBase, IDisposable
{
    [Inject] protected AppState State { get; set; } = null!;
    [Inject] protected UiText T { get; set; } = null!;

    protected override void OnInitialized()
    {
        State.Changed += OnStateChanged;
    }

    private void OnStateChanged() => InvokeAsync(StateHasChanged);

    public virtual void Dispose()
    {
        State.Changed -= OnStateChanged;
        GC.SuppressFinalize(this);
    }
}
