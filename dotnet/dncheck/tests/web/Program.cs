using All;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSignalR();
builder.Services.AddHostedService<Clock>();
builder.Services.AddTransient<ByFactory>();
var app = builder.Build();
app.UseMiddleware<Stamp>();
app.UseMiddleware<ByFactory>();
app.UseMiddleware(typeof(ByType));
app.MapHub<Chat>("/chat");
app.MapControllers();
app.MapRazorPages();
app.MapGet("/sum", Handlers.Sum);
app.MapPost("/order", (Order order) => order.Name.Length);
app.Run();
