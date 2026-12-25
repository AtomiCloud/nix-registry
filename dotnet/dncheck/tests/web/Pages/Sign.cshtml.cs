using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace All.Pages;

public class Input
{
    public string Given { get; set; } = "";
}

public class SignModel : PageModel
{
    [BindProperty]
    public string Bound { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public int Page1 { get; set; }

    [BindProperty]
    public Input Input { get; set; } = new();

    public string Shown { get; private set; } = "";

    public int DeadProperty { get; set; }

    public void OnGet(int id) => this.Shown = this.Bound + this.Input.Given + id + this.Page1;

    public async Task<IActionResult> OnPostAsync() => await Task.FromResult(this.Page());

    public IActionResult OnPostDelete(int id) => this.RedirectToPage(new { id });

    [NonHandler]
    public void OnGetDead() => this.Shown = "";

    public void OngoingDead() => this.Shown = "";

    public int DeadHelper() => 1;

    private void OnPutDead() => this.Shown = "";
}

public class AloneModel : PageModel
{
    public void OnGet() => this.ViewData["a"] = 1;
}
