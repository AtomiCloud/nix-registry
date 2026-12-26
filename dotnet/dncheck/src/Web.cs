using Microsoft.CodeAnalysis;

namespace DnCheck;

/// <summary>
/// What ASP.NET Core finds by itself, by the conventions of its own code: which classes it creates, which of their methods it calls and which properties it sets.
/// A member that no convention names is checked like any other.
/// </summary>
internal sealed class Web(Compilation compilation)
{
    private const string Namespace = "Microsoft.AspNetCore";

    private static readonly string[] Verbs = ["Get", "Post", "Put", "Delete", "Patch", "Head", "Options"];

    // MVC goes by the end of the name alone, but only where there is MVC: a class that is one by its base, or a call that brings it.
    private readonly Lazy<bool> hasMvc = new(() => compilation.GetTypeByMetadataName(Namespace + ".Mvc.ControllerAttribute") is not null
        && compilation.SyntaxTrees.Any(t => t.GetRoot().DescendantTokens().Any(n => n.ValueText is "ControllerBase" or "Controller" or "ApiController" or "ViewComponent" or "AddMvc" or "AddMvcCore" or "AddControllers" or "AddControllersWithViews" or "AddRazorPages")));

    /// <summary>A file of HTML with code in it. The compiler sees the code that Razor makes of it, and there each line says where it comes from.</summary>
    public static bool IsPage(string path) => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase);

    public enum Part
    {
        None,
        Controller,
        Page,
        ViewComponent,
        TagHelper,

        /// <summary>A Blazor component with a route of its own. Any other is named by whoever shows it.</summary>
        Component,
    }

    public Part Of(INamedTypeSymbol type)
    {
        if (type is not { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false, IsGenericType: false }) return Part.None;
        if (type.AllInterfaces.Any(i => Is(i, "IComponent"))) return type.GetAttributes().Any(a => Is(a.AttributeClass, "RouteAttribute")) ? Part.Component : Part.None;
        if (type.DeclaredAccessibility != Accessibility.Public || type.ContainingType is not null) return Part.None;
        if (type.AllInterfaces.Any(i => Is(i, "ITagHelper"))) return Part.TagHelper;
        if (HasOrInherits(type, "PageModelAttribute")) return Part.Page;
        if (((type.Name.EndsWith("ViewComponent", StringComparison.OrdinalIgnoreCase) && this.hasMvc.Value) || HasOrInherits(type, "ViewComponentAttribute")) && !HasOrInherits(type, "NonViewComponentAttribute")) return Part.ViewComponent;
        if (((type.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase) && this.hasMvc.Value) || HasOrInherits(type, "ControllerAttribute")) && !HasOrInherits(type, "NonControllerAttribute")) return Part.Controller;
        return Part.None;
    }

    /// <summary>Whether it calls this method of such a class, or of one that the class derives from.</summary>
    public static bool Calls(Part part, INamedTypeSymbol type, IMethodSymbol method)
    {
        if (method is not { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public, IsStatic: false, IsAbstract: false, IsGenericMethod: false }) return false;
        return part switch
        {
            Part.Controller => !Has(method, "NonActionAttribute") && !(method.Name == "Dispose" && method.Parameters.IsEmpty) && (HasRoute(type, method) || !IsApi(type)),
            Part.Page => !Has(method, "NonHandlerAttribute") && Verbs.Any(v => method.Name.StartsWith("On" + v, StringComparison.Ordinal) && (method.Name.Length == v.Length + 2 || !char.IsLower(method.Name[v.Length + 2]))),
            Part.ViewComponent => method.Name is "Invoke" or "InvokeAsync",
            _ => false,
        };
    }

    // An API controller has no route by its name. With none given, the program does not even start.
    private static bool HasRoute(INamedTypeSymbol type, IMethodSymbol method)
    {
        static bool Gives(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.AllInterfaces.Any(i => i.Name == "IRouteTemplateProvider") == true);
        for (var m = method; m is not null; m = m.OverriddenMethod)
        {
            if (Gives(m)) return true;
        }
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (Gives(t)) return true;
        }
        return false;
    }

    private static bool IsApi(INamedTypeSymbol type) => HasOrInherits(type, "ApiControllerAttribute") || type.ContainingAssembly.GetAttributes().Any(a => a.AttributeClass is { } own && Derives(own, "ApiControllerAttribute"));

    /// <summary>What it does with a property: set it from a request, a service, markup or the state it kept, and for some also read it again.</summary>
    public static Use Fills(IPropertySymbol property)
    {
        var use = Use.None;
        foreach (var attribute in property.GetAttributes().Select(a => a.AttributeClass).OfType<INamedTypeSymbol>().Where(IsWeb))
        {
            if (attribute.Name is "ParameterAttribute" or "TempDataAttribute" or "ViewDataAttribute" or "PersistentStateAttribute" || Derives(attribute, "CascadingParameterAttributeBase")) use |= Use.Read | Use.Write | Use.Framework;
            else if (attribute.Name is "BindPropertyAttribute" or "InjectAttribute" || attribute.AllInterfaces.Any(i => i.Name == "IBindingSourceMetadata")) use |= Use.Write | Use.Framework;
        }
        return use;
    }

    /// <summary>Whether every property of the class that others can set is filled.</summary>
    public static bool FillsAll(Part part, INamedTypeSymbol type) => part == Part.TagHelper || HasOrInherits(type, "BindPropertiesAttribute");

    public static bool IsHub(INamedTypeSymbol type) => Derives(type, "Hub");

    public static bool IsComponent(ITypeSymbol type) => type.AllInterfaces.Any(i => Is(i, "IComponent"));

    /// <summary>The result writes out the value that it is made with.</summary>
    public static bool IsResult(INamedTypeSymbol type) => Derives(type, "ObjectResult") || Derives(type, "JsonResult");

    private static bool Derives(INamedTypeSymbol type, string name)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (Is(t, name)) return true;
        }
        return false;
    }

    private static bool HasOrInherits(INamedTypeSymbol type, string attribute)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t.GetAttributes().Any(a => a.AttributeClass is { } own && Derives(own, attribute))) return true;
        }
        return false;
    }

    private static bool Has(IMethodSymbol method, string attribute)
    {
        for (var m = method; m is not null; m = m.OverriddenMethod)
        {
            if (m.GetAttributes().Any(a => Is(a.AttributeClass, attribute))) return true;
        }
        return false;
    }

    private static bool Is(INamedTypeSymbol? type, string name) => type?.Name == name && IsWeb(type);

    private static bool IsWeb(INamedTypeSymbol type) => type.ContainingNamespace?.ToDisplayString().StartsWith(Namespace, StringComparison.Ordinal) == true;
}
