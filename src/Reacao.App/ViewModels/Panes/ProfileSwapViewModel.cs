using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Um perfil da mesma família, verificado com os esforços do último cálculo.</summary>
public sealed record SwapRow(string Designation, double MassPerMeter, double? Utilization, string Status, bool Ok, bool IsCurrent, Section Section)
{
    public string Mass => MassPerMeter.ToString("0.0", Localizer.Instance.Culture);

    public string Percent => Utilization is { } u ? u.ToString("P0", Localizer.Instance.Culture) : "—";

    public string Mark => IsCurrent ? "●" : "";
}

/// <summary>
/// Janelinha de troca de perfil (pedido do João, 20/12, item 4): os perfis da família do catálogo da barra, do mais leve ao
/// mais pesado, cada um verificado pela mesma fachada com os esforços do último cálculo. Os esforços não mudam com o
/// perfil (sem recalcular a estrutura); depois de trocar, é preciso calcular de novo.
/// </summary>
public sealed partial class ProfileSwapViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly ModelDocument _document;
    private readonly IDesignForces _forces;
    private readonly IMemberDesigner _designer;

    public ProfileSwapViewModel(Localizer l, int member, ModelDocument document, IDesignForces forces, IMemberDesigner? designer = null)
    {
        _l = l;
        Member = member;
        _document = document;
        _forces = forces;
        _designer = designer ?? new SteelMemberDesigner();
        Title = l.Format("swap.title", member, document.Members[member].Section.Name);
    }

    public int Member { get; }

    public string Title { get; }

    public ObservableCollection<SwapRow> Rows { get; } = [];

    [ObservableProperty]
    private SwapRow? _selected;

    [ObservableProperty]
    private string _message = "";

    /// <summary>Verifica a família inteira; falso quando a seção não é de catálogo (nada a oferecer).</summary>
    public async Task<bool> LoadAsync()
    {
        var current = _document.Members[Member].Section;
        if (Family(current) is not { } family)
        {
            Message = _l["swap.noCatalog"];
            return false;
        }

        var lying = Math.Abs(family.Current.ToCoreSection().InertiaY - current.InertiaY) > 1e-3 * current.InertiaY;
        var rows = await Task.Run(() => family.Profiles
            .OrderBy(p => p.MassPerMeter)
            .Select(p => Check(p, lying ? BendingAxis.Y : BendingAxis.X, p == family.Current))
            .ToList());
        foreach (var r in rows)
            Rows.Add(r);
        // Abre no mais leve que atende; se nenhum atende, no atual.
        Selected = Rows.FirstOrDefault(r => r.Ok) ?? Rows.FirstOrDefault(r => r.IsCurrent);
        Message = _l["swap.note"];
        return true;
    }

    private SwapRow Check(CatalogProfile profile, BendingAxis axis, bool isCurrent)
    {
        var section = isCurrent ? _document.Members[Member].Section : profile.ToCoreSection(axis);
        var edited = PropertyEdits.SetMembers([Member], new MemberChanges { Section = section }).Apply(_document);
        var result = _designer.Check(ModelBridge.ToModel(edited), _forces, [Member]).Single();
        var ok = result.Status == CheckStatus.Ok;
        return new SwapRow(profile.Designation, profile.MassPerMeter, result.Status == CheckStatus.NotChecked ? null : result.Utilization,
            _l["checks.status." + result.Status], ok, isCurrent, section);
    }

    /// <summary>Perfis da família do catálogo da seção (pela referência gravada ou pelo nome e área, como a fachada).</summary>
    private static (CatalogProfile Current, IReadOnlyList<CatalogProfile> Profiles)? Family(Section section)
    {
        foreach (var catalog in ProfileCatalogs.All)
        {
            if (section.Profile is { } reference && reference.Catalog != catalog.Name)
                continue;
            if (!catalog.TryFind(section.Profile?.Designation ?? section.Name, out var p))
                continue;
            if (section.Profile is null && Math.Abs(p.Properties.Area - section.Area) > 0.01 * section.Area)
                continue;
            return (p, catalog.Family(p.Family).Profiles);
        }

        return null;
    }
}
