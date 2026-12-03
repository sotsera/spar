using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Spar;

namespace SqlTool.Recipes;

/// <summary>Brings the data an older version left up to this one, once per upgrade.</summary>
public static class RecipeUpgrade
{
    private static readonly AppVersion RenamedSource = new(2, 0, 0);

    /// <summary>
    /// Recipes saved before 2.0 named their table "table"; 2.0 calls it "source". A recipe that already has "source" is
    /// left as it is, so a run cut short finishes at the next start.
    /// </summary>
    public static async ValueTask RunAsync(AppVersion from, AppVersion to, IServiceProvider services)
    {
        if (from >= RenamedSource)
        {
            return;
        }

        var recipes = Path.Combine(services.GetRequiredService<SparFolders>().Data, "recipes");
        if (!Directory.Exists(recipes))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(recipes, "*.json"))
        {
            var recipe = JsonNode.Parse(await File.ReadAllTextAsync(file)) as JsonObject;
            if (recipe is null || !recipe.TryGetPropertyValue("table", out var table))
            {
                continue;
            }

            recipe.Remove("table");
            recipe["source"] = table;

            // Staged, then moved over the old file, so a crash leaves the old recipe or the new one, never half.
            var staged = file + ".new";
            await File.WriteAllTextAsync(staged, recipe.ToJsonString());
            File.Move(staged, file, overwrite: true);
        }
    }
}
