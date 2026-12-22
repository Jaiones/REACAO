using Reacao.Connections.Design;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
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
    private readonly IMemberDesigner? _designer;
    private readonly (CatalogProfile Current, IReadOnlyList<CatalogProfile> Profiles)? _family;

    public ProfileSwapViewModel(Localizer l, int member, ModelDocument document, IDesignForces forces, IMemberDesigner? designer = null)
    {
        _l = l;
        Member = member;
        _document = document;
        _forces = new CachedForces(forces);
        _designer = designer;
        Title = l.Format("swap.title", member, document.Members[member].Section.Name);
        _family = Family(document.Members[member].Section);
    }

    public int Member { get; }

    public string Title { get; }

    public ObservableCollection<SwapRow> Rows { get; } = [];

    [ObservableProperty]
    private SwapRow? _selected;

    [ObservableProperty]
    private string _message = "";

    /// <summary>A seção da barra é de catálogo e há família para comparar.</summary>
    public bool HasFamily => _family is not null;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Verifica a família: o perfil atual primeiro e depois os outros, do mais leve ao mais pesado, em lotes paralelos. As
    /// linhas entram a cada lote (a janela já aberta vai se enchendo); no fim, escolhe o mais leve que atende, se o
    /// usuário ainda não escolheu outro.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_family is not { } family)
        {
            Message = _l["swap.noCatalog"];
            return;
        }

        var current = _document.Members[Member].Section;
        var lying = Math.Abs(family.Current.ToCoreSection().InertiaY - current.InertiaY) > 1e-3 * current.InertiaY;
        var axis = lying ? BendingAxis.Y : BendingAxis.X;
        var others = family.Profiles.Where(p => p != family.Current).OrderBy(p => p.MassPerMeter).ToList();
        IsBusy = true;
        try
        {
            // O atual sozinho enche o cache dos esforços; os outros leem dele em paralelo.
            Insert((await Task.Run(() => Check(family.Current, axis, true), cancellationToken))!);
            Selected = Rows[0];
            var batch = Math.Max(4, 2 * Environment.ProcessorCount);
            for (var i = 0; i < others.Count; i += batch)
            {
                Message = _l.Format("swap.progress", Rows.Count, others.Count + 1);
                var chunk = others.Skip(i).Take(batch).ToList();
                var rows = await Task.Run(() => chunk.AsParallel().WithCancellation(cancellationToken).Select(p => Check(p, axis, false)).ToList(),
                    cancellationToken);
                foreach (var r in rows.OfType<SwapRow>())
                    Insert(r);
            }

            // Antes de IsBusy = false: quem espera o fim da carga lê Selected logo em seguida.
            if (Selected is { IsCurrent: true })
                Selected = Rows.FirstOrDefault(r => r.Ok) ?? Selected;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            IsBusy = false;
        }

        Message = _l["swap.note"];
    }

    /// <summary>Põe a linha na posição da massa (a lista fica do mais leve ao mais pesado enquanto enche).</summary>
    private void Insert(SwapRow row)
    {
        var at = 0;
        while (at < Rows.Count && Rows[at].MassPerMeter <= row.MassPerMeter)
            at++;
        Rows.Insert(at, row);
    }

    private SwapRow? Check(CatalogProfile profile, BendingAxis axis, bool isCurrent)
    {
        var current = _document.Members[Member].Section;
        var composite = current.Profile is { Arrangement: not null } reference;
        // Composta (dupla cantoneira, duplo U, I com chapas...): cada perfil da família na mesma disposição; o que não monta
        // nessa disposição (chapa maior que a mesa, por exemplo) fica fora da lista.
        var section = isCurrent ? current
            : composite ? Composite(current.Profile! with { Designation = profile.Designation })
            : profile.ToCoreSection(axis);
        if (section is null)
            return null;
        var edited = PropertyEdits.SetMembers([Member], new MemberChanges { Section = section }).Apply(_document);
        var model = ModelBridge.ToModel(edited);
        var result = (_designer ?? MemberChecksViewModel.Steel(model)).Check(model, _forces, [Member]).Single();
        var ok = result.Status == CheckStatus.Ok;
        var mass = composite ? section.Area * CatalogProfile.SteelDensity : profile.MassPerMeter;
        return new SwapRow(profile.Designation, mass, result.Status == CheckStatus.NotChecked ? null : result.Utilization,
            _l["checks.status." + result.Status], ok, isCurrent, section);
    }

    private static Section? Composite(CatalogReference reference) =>
        CompositeReferences.Build(reference, UserProfileRegistry.Shared) is { } c ? CompositeReferences.ToSection(c) : null;

    /// <summary>Perfis da família do catálogo da seção (pela referência gravada ou pelo nome e área, como a fachada).</summary>
    private static (CatalogProfile Current, IReadOnlyList<CatalogProfile> Profiles)? Family(Section section)
    {
        foreach (var catalog in ProfileCatalogs.WithUser)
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

/// <summary>
/// Guarda os esforços já lidos: os perfis da família pedem as mesmas seções, e a fonte (resultado do cálculo) não promete
/// ser segura entre threads, então só a primeira leitura de cada chave passa por ela, uma por vez.
/// </summary>
internal sealed class CachedForces(IDesignForces source) : IDesignForces
{
    private readonly object _gate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), IReadOnlyList<SectionForces>> _stations = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string), double?> _deflections = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, string, double), SectionForces?> _at = new();

    public IReadOnlyList<DesignCombination> Combinations => source.Combinations;

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
        _stations.TryGetValue((memberId, combination), out var v) ? v : Read(_stations, (memberId, combination), () => source.Stations(memberId, combination));

    public double? Deflection(int memberId, string combination) =>
        _deflections.TryGetValue((memberId, combination), out var v) ? v : Read(_deflections, (memberId, combination), () => source.Deflection(memberId, combination));

    public SectionForces? ForcesAt(int memberId, string combination, double x) =>
        _at.TryGetValue((memberId, combination, x), out var v) ? v : Read(_at, (memberId, combination, x), () => source.ForcesAt(memberId, combination, x));

    private TValue Read<TKey, TValue>(System.Collections.Concurrent.ConcurrentDictionary<TKey, TValue> cache, TKey key, Func<TValue> read)
        where TKey : notnull
    {
        lock (_gate)
            return cache.GetOrAdd(key, _ => read());
    }
}
