using Microsoft.Extensions.DependencyInjection;
using Spar;
using SqlTool.CopyJobs;

namespace SqlTool.Recipes;

/// <summary>
/// What opens the tool from outside (Program.cs): a link naming a saved recipe, or recipe files. Both are untrusted:
/// any web page can open a link with the tool's scheme, and any file can be named.
/// </summary>
public static class OpenedRecipes
{
    private const string Prefix = "recipe/";

    public static void Queue(OpenRequest request, IServiceProvider services)
    {
        var queue = services.GetRequiredService<RecipeQueue>();
        if (request.Link is { } link)
        {
            // sqltool:recipe/nightly names a recipe saved in the tool's own folder; nothing else in a link is used.
            var path = link.AbsolutePath;
            var name = path.StartsWith(Prefix, StringComparison.Ordinal) ? path[Prefix.Length..] : "";
            if (IsPlainName(name))
            {
                var recipes = Path.Combine(services.GetRequiredService<SparFolders>().Data, "recipes");
                queue.TryAdd(Path.Combine(recipes, name + ".sqlrecipe"));
            }

            return;
        }

        // TryAdd takes recipes only: a SQL script opened with the tool is left to the query editor, not shown here.
        foreach (var file in request.Files)
        {
            queue.TryAdd(file);
        }
    }

    // Letters, digits, '-' and '_' only, so a link cannot name a file outside the recipes folder ("../", "C:").
    private static bool IsPlainName(string name) =>
        name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
