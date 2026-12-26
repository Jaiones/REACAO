using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Tipo de família de cada barra do pacote: o carregado ou um novo, duplicado de outro da mesma família.</summary>
internal sealed class FamilyTypes(Document doc, RevitPackage package)
{
    private readonly List<LoadedType> _types = ModelReader.LoadedTypes(doc);
    private readonly Dictionary<(string Section, bool Column, bool Concrete), (FamilySymbol? Loaded, FamilySymbol? Source, RevitTypeRecipe? Recipe)> _found = [];

    public bool Has(RevitBar bar) => IsKnown(bar) || CanMake(bar);

    private bool IsKnown(RevitBar bar) => Find(bar) is var f && (f.Loaded ?? f.Source) is not null;

    private bool CanMake(RevitBar bar) => bar.Kind != RevitBarKind.Column && package.SectionOf(bar).Contour.Count > 0 && FamilyMaker.Template(doc) is not null;

    /// <summary>Seções destas barras que só saem com uma família nova.</summary>
    public IReadOnlyList<RevitSection> ToMake(IEnumerable<RevitBar> bars) => bars.Where(b => !IsKnown(b) && CanMake(b)).Select(package.SectionOf).DistinctBy(s => s.Name).ToList();

    /// <summary>Tipos que <see cref="Get"/> vai criar para estas barras.</summary>
    public IReadOnlyList<string> ToCreate(IEnumerable<RevitBar> bars) => bars.Select(b => (Bar: b, Found: Find(b)))
        .Where(x => x.Found is { Loaded: null, Source: not null }).Select(x => $"{NameFor(x.Bar)} ({x.Found.Source!.FamilyName})").Distinct().ToList();

    /// <summary>O tipo da barra, ativo; cria o que falta (precisa de transação aberta).</summary>
    public FamilySymbol Get(RevitBar bar, List<string> warnings)
    {
        var (symbol, source, recipe) = Find(bar);
        if (symbol is null)
        {
            if (source is null)
                throw new System.IO.InvalidDataException($"A seção {bar.Section} não tem família de {(bar.Kind == RevitBarKind.Column ? "pilar" : "quadro")} estrutural carregada. Nada foi mudado.");
            symbol = Create(source, recipe!, NameFor(bar), warnings);
            _found[KeyOf(bar)] = (symbol, null, null);
        }

        if (!symbol.IsActive)
            symbol.Activate();
        return symbol;
    }

    private FamilySymbol Create(FamilySymbol source, RevitTypeRecipe recipe, string name, List<string> warnings)
    {
        var names = source.Family.GetFamilySymbolIds().Select(id => RevitNames.Key(doc.GetElement(id).Name)).ToHashSet();
        var free = name;
        for (var i = 1; names.Contains(RevitNames.Key(free)); i++)
            free = i == 1 ? $"{name} (Reação)" : $"{name} (Reação {i})";
        var symbol = (FamilySymbol)source.Duplicate(free);
        var values = recipe.Parameters.Concat(recipe.Derived).ToList();
        foreach (var (parameter, value) in values)
        {
            if (symbol.LookupParameter(parameter) is { IsReadOnly: false, StorageType: StorageType.Double } p)
                p.Set(ModelReader.ToFeet(value));
        }

        // Parâmetro calculado por fórmula não aceita valor: confere o que ficou.
        doc.Regenerate();
        var wrong = values.Where(v => symbol.LookupParameter(v.Key) is { StorageType: StorageType.Double } p && Math.Abs(ModelReader.ToMeters(p.AsDouble()) - v.Value) > 0.0001)
            .Select(v => v.Key).ToList();
        if (wrong.Count > 0)
            warnings.Add($"Tipo {free} criado na família {source.FamilyName}, mas a família não aceitou {string.Join(", ", wrong)}: confira o tipo.");
        return symbol;
    }

    private (FamilySymbol? Loaded, FamilySymbol? Source, RevitTypeRecipe? Recipe) Find(RevitBar bar)
    {
        var key = KeyOf(bar);
        if (_found.TryGetValue(key, out var found))
            return found;
        var section = package.SectionOf(bar);
        var category = key.Column ? BuiltInCategory.OST_StructuralColumns : BuiltInCategory.OST_StructuralFraming;
        var types = _types.Where(t => t.Symbol.Category?.BuiltInCategory == category).ToList();
        if (types.FirstOrDefault(t => t.Section.Matches(section)) is { } loaded)
            return _found[key] = (loaded.Symbol, null, null);
        foreach (var t in NamingUtils.IsValidName(NameFor(bar)) ? types : [])
        {
            var concrete = key.Concrete && t.Symbol.Family.StructuralMaterialType is StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete;
            if (section.RecipeFor(t.Section, concrete) is { } recipe)
                return _found[key] = (null, t.Symbol, recipe);
        }

        return _found[key] = (null, null, null);
    }

    private (string, bool Column, bool Concrete) KeyOf(RevitBar bar) => (bar.Section, bar.Kind == RevitBarKind.Column, IsConcrete(bar));

    private bool IsConcrete(RevitBar bar) => package.MaterialOf(bar).Kind is RevitMaterialKind.Concrete or RevitMaterialKind.PrecastConcrete;

    /// <summary>Nome do tipo novo: no concreto, como o Revit escreve ("300 x 450 mm"); nos outros, o do perfil.</summary>
    private string NameFor(RevitBar bar)
    {
        var s = package.SectionOf(bar);
        return !IsConcrete(bar) || s.Shape == RevitShape.Other ? s.Name
            : s.Shape == RevitShape.Round ? $"{s.Height * 1000:0.#} mm"
            : $"{s.Width * 1000:0.#} x {s.Height * 1000:0.#} mm";
    }
}
