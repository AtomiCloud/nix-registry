using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.SignalR;

namespace All;

public class Order
{
    public string Name { get; set; } = "";

    public int DeadUnread { get; set; }
}

public static class Handlers
{
    public static int Sum(int a, int b) => a + b;

    public static int DeadHandler(int a) => a;
}

public record Wind(int Force);

public record Weather(string Sky, Wind Wind);

public record Forecast(string Text);

public record Said(string Words);

public class HomeController : Controller
{
    public IActionResult Index() => this.View();

    public async Task<int> Total(int id, CancellationToken cancelDead) => await Task.FromResult(id);

    public ActionResult<Weather> Today() => new Weather("sun", new Wind(3));

    public IActionResult Tomorrow() => this.Ok(new Forecast("rain"));

    [NonAction]
    public int DeadNonAction() => 1;

    public static int DeadStatic() => 1;

    protected int DeadProtected() => 1;

    private int DeadPrivate() => 1;
}

[Route("api")]
public class PlainController
{
    [HttpGet]
    public int ByAttribute() => 1;

    public int ByName(Order body) => body.Name.Length;
}

public abstract class BaseController : ControllerBase
{
    public int Inherited() => 1;
}

public class ChildController : BaseController;

public class Loose : ControllerBase
{
    public int NoSuffix() => 1;
}

public class CartViewComponent : ViewComponent
{
    public IViewComponentResult Invoke(int count) => this.View(count);

    public int DeadInComponent() => 1;
}

[HtmlTargetElement("big")]
public class BigTagHelper : TagHelper
{
    public int Size { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output) => output.Attributes.SetAttribute("data-size", this.Size);

    public int DeadInTagHelper() => 1;
}

public class Chat : Hub
{
    public async Task Send(string text) => await this.Clients.All.SendAsync("got", text);

    public override Task OnConnectedAsync() => base.OnConnectedAsync();

    public async Task Tell(Order order) => await this.Clients.All.SendAsync("told", new Said(order.Name));

    private int DeadInHub() => 1;
}

public interface IListener
{
    Task Heard(string text);
}

public class DeadChat : Hub<IListener>
{
    public Task DeadSay(string text) => this.Clients.All.Heard(text);
}

public class Clock : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;

    public int DeadInService() => 1;
}

public class DeadService : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}

public class Stamp(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ILogger<Stamp> log)
    {
        log.LogInformation("stamp");
        await next(context);
    }

    public int DeadInMiddleware() => 1;
}

public class ByFactory : IMiddleware
{
    public Task InvokeAsync(HttpContext context, RequestDelegate next) => next(context);
}

public class ByType(RequestDelegate next)
{
    public Task Invoke(HttpContext context) => next(context);
}

public class DeadFilter : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context) => context.HttpContext.Items["t"] = 1;
}

public class DeadType
{
    public int DeadNever() => 1;
}
