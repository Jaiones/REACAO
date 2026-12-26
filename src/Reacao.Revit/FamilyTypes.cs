using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.DB.Structure.StructuralSections;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Tipo de família de cada barra do pacote: o carregado ou um novo, duplicado de outro da mesma família.</summary>
internal sealed class FamilyTypes(Document doc, RevitPackage package)
{
    private readonly List<LoadedType> _types = ModelReader.LoadedTypes(doc);
    private readonly Dictionary<(string Section, bool Column, bool Concrete), (FamilySymbol? Loaded, FamilySymbol? Source, RevitTypeRecipe? Recipe)> _found = [];

    private readonly Lazy<string?> _columnFile = new(() => FamilyMaker.InLibrary(doc, "Concreto-Retangular-Coluna.rfa", "M_Concreto-Retangular-Coluna.rfa",
        "M_Concrete-Rectangular-Column.rfa", "Concrete-Rectangular-Column.rfa"));

    public bool Has(RevitBar bar) => IsKnown(bar) || CanMake(bar) || CanLoad(bar);

    private bool CanLoad(RevitBar bar) => bar.Kind == RevitBarKind.Column && IsConcrete(bar) && package.SectionOf(bar).Shape == RevitShape.Rectangle && _columnFile.Value is not null;

    /// <summary>A família de pilar retangular da biblioteca do Revit, quando o projeto não tem nenhuma que sirva a uma destas barras.</summary>
    public string? ToLoad(IEnumerable<RevitBar> bars) => bars.Any(b => !IsKnown(b) && CanLoad(b)) ? _columnFile.Value : null;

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
            symbol = recipe is null ? CreateNative(source, package.SectionOf(bar), NameFor(bar), warnings) : Create(source, recipe, NameFor(bar), warnings);
            _found[KeyOf(bar)] = (symbol, null, null);
        }

        if (!symbol.IsActive)
            symbol.Activate();
        return symbol;
    }

    /// <summary>Tipo de família da biblioteca do Revit (W, barra redonda): as medidas e as propriedades são os parâmetros de seção dele, iguais em qualquer idioma.</summary>
    private FamilySymbol CreateNative(FamilySymbol source, RevitSection section, string name, List<string> warnings)
    {
        var symbol = (FamilySymbol)source.Duplicate(FreeName(source, name));
        void Set(BuiltInParameter id, double value, ForgeTypeId unit)
        {
            if (symbol.get_Parameter(id) is { IsReadOnly: false, StorageType: StorageType.Double } p)
                p.Set(UnitUtils.ConvertToInternalUnits(value, unit));
        }

        // Área antes da troca: o peso por metro acompanha a proporção, em qualquer unidade.
        var area = source.get_Parameter(BuiltInParameter.STRUCTURAL_SECTION_AREA)?.AsDouble() ?? 0;
        if (section.Shape == RevitShape.Round)
        {
            Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_DIAMETER, section.Height, UnitTypeId.Meters);
        }
        else
        {
            Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_HEIGHT, section.Height, UnitTypeId.Meters);
            Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_WIDTH, section.Width, UnitTypeId.Meters);
            Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_FLANGETHICKNESS, section.FlangeThickness, UnitTypeId.Meters);
            Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_WEBTHICKNESS, section.WebThickness, UnitTypeId.Meters);
        }

        Set(BuiltInParameter.STRUCTURAL_SECTION_AREA, section.Area, UnitTypeId.SquareMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_MOMENT_OF_INERTIA_STRONG_AXIS, section.StrongInertia, UnitTypeId.MetersToTheFourthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_MOMENT_OF_INERTIA_WEAK_AXIS, section.WeakInertia, UnitTypeId.MetersToTheFourthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_TORSIONAL_MOMENT_OF_INERTIA, section.Torsion, UnitTypeId.MetersToTheFourthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_WARPING_CONSTANT, section.Warping, UnitTypeId.MetersToTheSixthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_ELASTIC_MODULUS_STRONG_AXIS, 2 * section.StrongInertia / section.Height, UnitTypeId.CubicMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_ELASTIC_MODULUS_WEAK_AXIS, 2 * section.WeakInertia / section.Width, UnitTypeId.CubicMeters);

        // O pacote não traz estas; zero é melhor que o número do tipo copiado.
        foreach (var id in new[]
                 {
                     BuiltInParameter.STRUCTURAL_SECTION_COMMON_PLASTIC_MODULUS_STRONG_AXIS, BuiltInParameter.STRUCTURAL_SECTION_COMMON_PLASTIC_MODULUS_WEAK_AXIS,
                     BuiltInParameter.STRUCTURAL_SECTION_COMMON_TORSIONAL_MODULUS, BuiltInParameter.STRUCTURAL_SECTION_COMMON_SHEAR_AREA_STRONG_AXIS,
                     BuiltInParameter.STRUCTURAL_SECTION_COMMON_SHEAR_AREA_WEAK_AXIS, BuiltInParameter.STRUCTURAL_SECTION_COMMON_PERIMETER,
                 })
            Set(id, 0, UnitTypeId.General);
        if (area > 0 && symbol.get_Parameter(BuiltInParameter.STRUCTURAL_SECTION_COMMON_NOMINAL_WEIGHT) is { IsReadOnly: false, StorageType: StorageType.Double } weight)
            weight.Set(weight.AsDouble() * UnitUtils.ConvertToInternalUnits(section.Area, UnitTypeId.SquareMeters) / area);

        doc.Regenerate();
        var made = ModelReader.SectionOf(symbol);
        if (Math.Abs(made.Height - section.Height) > 0.0001 || Math.Abs(made.Width - section.Width) > 0.0001
            || Math.Abs(made.FlangeThickness - section.FlangeThickness) > 0.0001 || Math.Abs(made.WebThickness - section.WebThickness) > 0.0001)
            warnings.Add($"Tipo {symbol.Name} criado na família {source.FamilyName}, mas a família não aceitou todas as medidas: confira o tipo.");
        return symbol;
    }

    /// <summary>O tipo I ou redondo carregado mais perto da seção, para copiar; nulo se a seção não é uma dessas ou não há família dela.</summary>
    private static FamilySymbol? NativeSource(RevitSection section, List<LoadedType> types)
    {
        StructuralSectionShape? wanted = section.Shape == RevitShape.Round ? StructuralSectionShape.RoundBar
            : section is { FlangeThickness: > 0, WebThickness: > 0 } ? StructuralSectionShape.IParallelFlange : null;
        return types.Where(t => t.Symbol.get_Parameter(section.Shape == RevitShape.Round
                ? BuiltInParameter.STRUCTURAL_SECTION_COMMON_DIAMETER : BuiltInParameter.STRUCTURAL_SECTION_COMMON_HEIGHT) is { IsReadOnly: false })
            .OrderBy(t => Math.Abs(t.Section.Height - section.Height)).FirstOrDefault(t =>
        {
            using var shape = t.Symbol.GetStructuralSection();
            return wanted is not null && shape?.StructuralSectionShape == wanted;
        })?.Symbol;
    }

    private string FreeName(FamilySymbol source, string name)
    {
        var names = source.Family.GetFamilySymbolIds().Select(id => RevitNames.Key(doc.GetElement(id).Name)).ToHashSet();
        var free = name;
        for (var i = 1; names.Contains(RevitNames.Key(free)); i++)
            free = i == 1 ? $"{name} (Reação)" : $"{name} (Reação {i})";
        return free;
    }

    private FamilySymbol Create(FamilySymbol source, RevitTypeRecipe recipe, string name, List<string> warnings)
    {
        var free = FreeName(source, name);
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

        return _found[key] = (null, key.Concrete || !NamingUtils.IsValidName(NameFor(bar)) ? null : NativeSource(section, types), null);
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
