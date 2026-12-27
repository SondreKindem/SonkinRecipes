namespace SonkinRecipes.Core;

/// <summary>The field rules of the <c>menu/1</c> and <c>week-plan/1</c> formats.</summary>
public static class PlanningRules
{
    /// <summary>Trims text and removes empty values, so that a missing value is always null.</summary>
    public static void Normalize(Menu m)
    {
        m.Format = Menu.CurrentFormat;
        m.Title = m.Title?.Trim() ?? "";
        m.Description = RecipeRules.Clean(m.Description);
        m.Tags = RecipeRules.CleanList(m.Tags);

        // JSON from other programs can hold null where the format has a list.
        m.Sections?.RemoveAll(s => s is null);
        foreach (var section in m.Sections ?? [])
        {
            section.Name = RecipeRules.Clean(section.Name);
            section.Items ??= [];
            section.Items.RemoveAll(d => d is null);
            foreach (var dish in section.Items)
            {
                dish.RecipeId = RecipeRules.Clean(dish.RecipeId);
                dish.Text = RecipeRules.Clean(dish.Text);
                dish.Note = RecipeRules.Clean(dish.Note);
            }
            section.Items.RemoveAll(d => d.RecipeId is null && d.Text is null);
        }
        m.Sections?.RemoveAll(s => s.Items.Count == 0);
        if (m.Sections is { Count: 0 }) m.Sections = null;
        if (m.Extra is { Count: 0 }) m.Extra = null;
    }

    public static void Normalize(WeekPlan w)
    {
        w.Format = WeekPlan.CurrentFormat;
        w.Title = RecipeRules.Clean(w.Title);
        w.Notes = RecipeRules.Clean(w.Notes);
        w.Entries?.RemoveAll(e => e is null);
        foreach (var entry in w.Entries ?? [])
        {
            entry.Meal = RecipeRules.Clean(entry.Meal);
            entry.RecipeId = RecipeRules.Clean(entry.RecipeId);
            entry.MenuId = RecipeRules.Clean(entry.MenuId);
            entry.Text = RecipeRules.Clean(entry.Text);
            entry.Note = RecipeRules.Clean(entry.Note);
        }
        w.Entries?.RemoveAll(e => e.RecipeId is null && e.MenuId is null && e.Text is null);
        if (w.Entries is { Count: 0 }) w.Entries = null;
        if (w.Extra is { Count: 0 }) w.Extra = null;
    }

    /// <summary>Returns what is wrong with a normalized menu, in words a person can act on.</summary>
    public static List<string> Validate(Menu m)
    {
        List<string> errors = [];
        if (m.Title == "") errors.Add("Give the menu a name.");
        if (m.Title.Length > RecipeRules.MaxTitleLength) errors.Add($"The name can be at most {RecipeRules.MaxTitleLength} characters.");
        if (m.Servings <= 0 || m.Dishes().Any(d => d.Servings <= 0)) errors.Add("Servings must be above 0.");
        return errors;
    }

    public static List<string> Validate(WeekPlan w)
    {
        List<string> errors = [];
        if (w.StartDate.DayOfWeek != DayOfWeek.Monday) errors.Add("A week starts on a Monday.");
        foreach (var entry in w.Entries ?? [])
        {
            if (entry.RecipeId is not null && entry.MenuId is not null) errors.Add("A planned meal can be a recipe or a menu, but not both.");
            if (entry.Date is { } date && WeekPlan.StartOf(date) != w.StartDate) errors.Add($"{date:O} is not in this week.");
            if (entry.Servings <= 0) errors.Add("Servings must be above 0.");
        }
        return errors.Distinct().ToList();
    }
}
