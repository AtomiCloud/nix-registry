using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace All.Components;

public partial class Label
{
    [Parameter]
    public string Text { get; set; } = "";

    [Parameter]
    public EventCallback Unread { get; set; }

    [JSInvokable]
    public int FromScript() => 1;

    public int DeadInComponent() => 1;
}

[Route("/code")]
public class CodeOnly : ComponentBase
{
    [CascadingParameter]
    public string? Theme { get; set; }

    protected override void OnInitialized() => this.StateHasChanged();
}

public class DeadComponent : ComponentBase;
