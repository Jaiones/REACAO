using Reacao.App.Localization;
using Reacao.Codes.Timber;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels.Panes;

// Tela da madeira (NBR 7190-1:2022, ADR 0202), separada da do aço e da do concreto.
public sealed partial class MemberChecksViewModel
{
    /// <summary>Tela das barras de madeira.</summary>
    public bool IsTimber { get; init; }

    /// <summary>Tela da madeira (NBR 7190-1): só as barras de madeira.</summary>
    public static MemberChecksViewModel Timber(Localizer l) =>
        new(l, new TimberMemberDesigner(), m => m.Material.Kind == MaterialKind.Timber, "checks.title.timber", "TimberChecks")
        {
            IsTimber = true,
        };
}
