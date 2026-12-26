using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Editor.Catalog;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Perfil da lista de cadastrados.</summary>
public sealed record UserProfileRow(UserProfile Profile, string Designation, string Shape, string Detail);

/// <summary>Cota no formulário: nome do catálogo, descrição, texto digitado e se pode ficar em branco.</summary>
public sealed partial class DimensionInput(UserProfilesViewModel owner, string name, string label, bool optional, string unit = "mm")
    : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>"mm", ou vazio nas inclinações (tangente).</summary>
    public string Unit { get; } = unit;

    public string Label { get; } = label;

    public bool Optional { get; } = optional;

    /// <summary>Texto de ajuda dentro da caixa (valor sugerido ou "opcional").</summary>
    [ObservableProperty]
    private string _placeholder = "";

    [ObservableProperty]
    private string _text = "";

    partial void OnTextChanged(string value) => owner.UpdatePreview();
}

/// <summary>Propriedade calculada para a prévia (símbolo, valor formatado e unidade).</summary>
public sealed record PropertyRow(string Symbol, string Value, string Unit);

/// <summary>
/// Cadastro de perfis do usuário (aba "Perfis do usuário"): escolhe o formato, digita as cotas em milímetros e vê na hora
/// o contorno e as propriedades que o Reação calcula. Gravar põe o perfil no catálogo do usuário (arquivo fora do modelo)
/// e na biblioteca, onde a escolha de seção e a ferramenta Barra o encontram.
/// </summary>
public sealed partial class UserProfilesViewModel : Document
{
    private readonly Func<IReadOnlyList<UserProfile>, string?> _save;
    private readonly UserProfileRegistry _registry;
    private string? _editing;
    private bool _filling;

    /// <param name="save">Grava a lista no arquivo; devolve a mensagem do erro, ou nulo se deu certo.</param>
    public UserProfilesViewModel(Localizer l, UserProfileRegistry registry, Func<IReadOnlyList<UserProfile>, string?> save)
    {
        L = l;
        _registry = registry;
        _save = save;
        Id = "UserProfiles";
        CanClose = true;
        CanFloat = true;
        Title = l["userProfiles.title"];
        foreach (var s in UserProfiles.Shapes)
            Shapes.Add(new Choice<UserShape>(ShapeLabel(s), s));
        BuildMaterials();
        L.OnLanguageChange(this, () =>
        {
            Title = L["userProfiles.title"];
            BuildMaterials();
            Refresh();
            BuildInputs(keep: true);
        });
        Refresh();
        NewProfile();
    }

    public Localizer L { get; }

    public ObservableCollection<UserProfileRow> Profiles { get; } = [];

    public ObservableCollection<Choice<UserShape>> Shapes { get; } = [];

    public ObservableCollection<DimensionInput> Dimensions { get; } = [];

    /// <summary>Materiais do perfil (aço, alumínio, madeira, concreto): dão a massa linear.</summary>
    public ObservableCollection<Choice<ProfileMaterial>> Materials { get; } = [];

    /// <summary>Classes da madeira (D20 a D60); valor "" é sem classe (600 kg/m³).</summary>
    public ObservableCollection<Choice<string>> TimberClassChoices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimber))]
    private Choice<ProfileMaterial>? _material;

    [ObservableProperty]
    private Choice<string>? _timberClass;

    public bool IsTimber => Material?.Value == ProfileMaterial.Timber;

    public ObservableCollection<PropertyRow> Properties { get; } = [];

    [ObservableProperty]
    private UserProfileRow? _selected;

    [ObservableProperty]
    private Choice<UserShape>? _shape;

    [ObservableProperty]
    private string _designation = "";

    /// <summary>Contorno da prévia (nulo enquanto as cotas não formam a seção).</summary>
    [ObservableProperty]
    private ProfileOutline? _outline;

    /// <summary>Problema das cotas ou da designação; vazio quando o perfil pode ser gravado.</summary>
    [ObservableProperty]
    private string _error = "";

    /// <summary>Aviso do último gravar ou excluir.</summary>
    [ObservableProperty]
    private string _message = "";

    /// <summary>"Novo perfil" ou "Editando W 150...".</summary>
    [ObservableProperty]
    private string _heading = "";

    public bool IsEditing => _editing is not null;

    public bool HasProfiles => Profiles.Count > 0;

    public bool CanSave => Error.Length == 0;

    /// <summary>Arquivo onde os perfis ficam (mostrado no rodapé).</summary>
    public string FilePath { get; init; } = "";

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(CanSave));

    partial void OnSelectedChanged(UserProfileRow? value)
    {
        if (value is not null && !_filling)
            Edit(value.Profile);
    }

    partial void OnShapeChanged(Choice<UserShape>? value)
    {
        if (!_filling)
            BuildInputs(keep: true);
    }

    partial void OnDesignationChanged(string value) => UpdatePreview();

    partial void OnMaterialChanged(Choice<ProfileMaterial>? value) => UpdatePreview();

    partial void OnTimberClassChanged(Choice<string>? value) => UpdatePreview();

    private void BuildMaterials()
    {
        var keep = Material?.Value ?? ProfileMaterial.Steel;
        var keepClass = TimberClass?.Value ?? "";
        _filling = true;
        Materials.Clear();
        foreach (var m in Enum.GetValues<ProfileMaterial>())
            Materials.Add(new Choice<ProfileMaterial>(MaterialLabel(m), m));
        TimberClassChoices.Clear();
        TimberClassChoices.Add(new Choice<string>(L["userProfiles.timberClass.none"], ""));
        foreach (var c in TimberClasses.All)
            TimberClassChoices.Add(new Choice<string>(L.Format("userProfiles.timberClass.item", c.Name, c.Density.ToString("0", L.Culture)), c.Name));
        Material = Materials.First(c => c.Value == keep);
        TimberClass = SelectClass(keepClass);
        _filling = false;
    }

    private string ShapeLabel(UserShape s) =>
        s.IsVariant ? $"{ProfileLibrary.Label(s.Shape)}, {L["userProfiles.variant." + s.Key]}" : ProfileLibrary.Label(s.Shape);

    private Choice<string> SelectClass(string? name) =>
        TimberClassChoices.FirstOrDefault(c => string.Equals(c.Value, name, StringComparison.OrdinalIgnoreCase)) ?? TimberClassChoices[0];

    private string MaterialLabel(ProfileMaterial m) => L["userProfiles.material." + UserProfiles.MaterialKey(m)];

    private string RowShape(UserProfile p)
    {
        var shape = ShapeLabel(UserProfiles.Shape(p.ShapeKey));
        if (p.Material == ProfileMaterial.Steel)
            return shape;
        return $"{shape} · {MaterialLabel(p.Material)}{(p.TimberClass is { } c ? " " + c : "")}";
    }

    /// <summary>Atualiza a lista pelo registro (depois de gravar ou de trocar o idioma).</summary>
    public void Refresh()
    {
        Profiles.Clear();
        foreach (var p in _registry.Profiles.OrderBy(p => p.Designation, StringComparer.CurrentCultureIgnoreCase))
            Profiles.Add(new UserProfileRow(p, p.Designation, RowShape(p), UserProfiles.Describe(p, L.Culture)));
        OnPropertyChanged(nameof(HasProfiles));
    }

    [RelayCommand]
    public void NewProfile()
    {
        _editing = null;
        _filling = true;
        Selected = null;
        Shape ??= Shapes.First(s => s.Value.Key == "UE-dobrado");
        Designation = "";
        Material = Materials.First(c => c.Value == ProfileMaterial.Steel);
        TimberClass = SelectClass("");
        _filling = false;
        BuildInputs(keep: false);
        Heading = L["userProfiles.new"];
        OnPropertyChanged(nameof(IsEditing));
    }

    /// <summary>Copia o perfil aberto como um perfil novo (para cadastrar uma série variando uma cota).</summary>
    [RelayCommand]
    public void Duplicate()
    {
        if (_editing is null)
            return;
        _editing = null;
        _filling = true;
        Selected = null;
        Designation += " " + L["userProfiles.copySuffix"];
        _filling = false;
        Heading = L["userProfiles.new"];
        OnPropertyChanged(nameof(IsEditing));
        UpdatePreview();
    }

    /// <summary>Grava o perfil do formulário (novo ou o que está sendo editado).</summary>
    [RelayCommand]
    private void SaveProfile() => Save();

    [RelayCommand]
    private void DeleteProfile() => Delete();

    public bool Save()
    {
        UpdatePreview();
        if (!CanSave)
            return false;
        var profile = Current();
        var list = _registry.Profiles.Where(p => p.Designation != _editing).Append(profile).ToList();
        if (_save(list) is { } error)
        {
            Message = L.Format("userProfiles.saveFailed", error);
            return false;
        }

        _registry.Set(list);
        Refresh();
        Message = L.Format(_editing is null ? "userProfiles.added" : "userProfiles.updated", profile.Designation);
        Edit(profile);
        return true;
    }

    /// <summary>Exclui o perfil aberto. Modelos que já usam a seção não mudam: guardam as propriedades.</summary>
    public bool Delete()
    {
        if (_editing is null)
            return false;
        var name = _editing;
        var list = _registry.Profiles.Where(p => p.Designation != name).ToList();
        if (_save(list) is { } error)
        {
            Message = L.Format("userProfiles.saveFailed", error);
            return false;
        }

        _registry.Set(list);
        Refresh();
        NewProfile();
        Message = L.Format("userProfiles.deleted", name);
        return true;
    }

    /// <summary>Abre um perfil cadastrado no formulário.</summary>
    public void Edit(UserProfile p)
    {
        _editing = p.Designation;
        _filling = true;
        Shape = Shapes.First(s => s.Value.Key == p.ShapeKey);
        Designation = p.Designation;
        Material = Materials.First(c => c.Value == p.Material);
        TimberClass = SelectClass(p.TimberClass);
        Selected = Profiles.FirstOrDefault(r => r.Designation == p.Designation);
        _filling = false;
        BuildInputs(keep: false);
        foreach (var d in Dimensions)
            d.Text = p.Dimensions.TryGetValue(d.Name, out var v) ? v.ToString("0.###", L.Culture) : "";
        Heading = L.Format("userProfiles.editing", p.Designation);
        OnPropertyChanged(nameof(IsEditing));
        UpdatePreview();
    }

    /// <summary>Perfil com o que está no formulário (cotas em branco ficam de fora).</summary>
    public UserProfile Current()
    {
        var dims = new Dictionary<string, double>();
        foreach (var d in Dimensions)
        {
            if (TryNumber(d.Text, out var v))
                dims[d.Name] = v;
            else if (d.Text.Trim().Length == 0 && Suggested(d.Name) is { } s)
                dims[d.Name] = s; // valor sugerido (ri = t, r = 2t) quando a caixa fica em branco
        }

        var material = Material?.Value ?? ProfileMaterial.Steel;
        return new UserProfile(Designation.Trim(), Shape!.Value.Key, dims, material,
            material == ProfileMaterial.Timber && TimberClass?.Value is { Length: > 0 } cl ? cl : null);
    }

    /// <summary>Recalcula a prévia: contorno, propriedades e o problema, se houver.</summary>
    public void UpdatePreview()
    {
        if (_filling || Shape is null)
            return;
        foreach (var d in Dimensions)
        {
            var s = Suggested(d.Name);
            d.Placeholder = s is { } v ? L.Format("userProfiles.suggested", v.ToString("0.##", L.Culture))
                : d.Optional ? L["userProfiles.optional"] : "";
        }

        var bad = Dimensions.FirstOrDefault(d => d.Text.Trim().Length > 0 && !TryNumber(d.Text, out _));
        if (bad is not null)
        {
            Show(null, L.Format("userProfiles.notANumber", bad.Name));
            return;
        }

        var others = _registry.Profiles.Select(p => p.Designation).Where(n => n != _editing);
        var current = Current();
        // Sem designação ainda: calcula a prévia com um nome provisório e avisa só da designação.
        var (profile, error) = UserProfiles.Build(current.Designation.Length == 0 ? current with { Designation = "\u0001" } : current, others);
        if (profile is not null && current.Designation.Length == 0)
            error = L["userProfiles.needDesignation"];
        Show(profile, error);
    }

    private void Show(CatalogProfile? profile, string? error)
    {
        Error = error ?? "";
        Properties.Clear();
        Outline = null;
        if (profile is null)
            return;
        var c = L.Culture;
        var p = profile.Properties;
        Properties.Add(new("A", (p.Area * 1e4).ToString("0.00", c), "cm²"));
        Properties.Add(new("m", profile.MassPerMeter.ToString("0.00", c), "kg/m"));
        Properties.Add(new("I_{x}", (p.Ix * 1e8).ToString("0.0", c), "cm⁴"));
        Properties.Add(new("I_{y}", (p.Iy * 1e8).ToString("0.0", c), "cm⁴"));
        Properties.Add(new("W_{x}", (p.Wx * 1e6).ToString("0.0", c), "cm³"));
        Properties.Add(new("W_{y}", (p.Wy * 1e6).ToString("0.0", c), "cm³"));
        Properties.Add(new("J", (p.J * 1e8).ToString("0.000", c), "cm⁴"));
        if (p.Cw is { } cw)
            Properties.Add(new("C_{w}", (cw * 1e12).ToString("0", c), "cm⁶"));
        try
        {
            Outline = ProfileOutline.FromCatalog(profile);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            Outline = null;
        }
    }

    private void BuildInputs(bool keep)
    {
        if (Shape is null)
            return;
        var old = Dimensions.ToDictionary(d => d.Name, d => d.Text);
        _filling = true;
        Dimensions.Clear();
        foreach (var d in Shape.Value.Dimensions)
        {
            var own = $"userProfiles.dim.{Shape.Value.Key}.{d.Name}";
            var input = new DimensionInput(this, d.Name, L[L.Has(own) ? own : "userProfiles.dim." + d.Name], d.Optional, d.Slope ? "" : "mm");
            if (keep && old.TryGetValue(d.Name, out var text))
                input.Text = text;
            Dimensions.Add(input);
        }

        _filling = false;
        UpdatePreview();
    }

    private double? Suggested(string name)
    {
        if (Shape is null)
            return null;
        var values = new Dictionary<string, double>();
        foreach (var d in Dimensions)
        {
            if (TryNumber(d.Text, out var v))
                values[d.Name] = v;
        }

        return Shape.Value.Defaults(values).TryGetValue(name, out var s) ? s : null;
    }

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
