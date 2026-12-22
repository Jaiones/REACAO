using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Armaduras editadas na janela do módulo Concreto (formato 26): gravar ou voltar à escolha automática.</summary>
public static class ReinforcementEdits
{
    /// <summary>Armaduras gravadas da barra, ou nulo (toda automática).</summary>
    public static MemberReinforcement? Of(ModelDocument d, int member) => d.Reinforcements.FirstOrDefault(r => r.Member == member);

    /// <summary>Grava as armaduras da barra; com tudo nulo, apaga a entrada.</summary>
    public static EditCommand Set(MemberReinforcement value) =>
        new("edit.reinforcement", d =>
        {
            var list = d.Reinforcements.RemoveAll(r => r.Member == value.Member);
            if (value is not { Bottom: null, Top: null, Stirrups: null, Longitudinal: null })
                list = list.Add(value);
            return d with { Reinforcements = list };
        }, value.Member);

    /// <summary>
    /// Grava a padronização por grupo (ConcreteMemberDesigner.Standardize): as armaduras das barras e as fundações do
    /// resultado trocam as que existiam com o mesmo número.
    /// </summary>
    public static EditCommand Standardize(IReadOnlyList<MemberReinforcement> members, IReadOnlyList<Foundation> foundations) =>
        new("edit.standardize", d => d with
        {
            Reinforcements = d.Reinforcements.RemoveAll(r => members.Any(m => m.Member == r.Member)).AddRange(members),
            Foundations = [.. d.Foundations.Select(f => foundations.FirstOrDefault(n => n.Id == f.Id) ?? f)],
        }, members.Count + foundations.Count);

    /// <summary>Volta a barra à escolha automática.</summary>
    public static EditCommand Clear(int member) => Set(new MemberReinforcement(member));

    /// <summary>Armaduras gravadas da laje (formato 34), ou nulo (toda automática).</summary>
    public static SlabReinforcement? OfSlab(ModelDocument d, int plate) => d.SlabReinforcements.FirstOrDefault(r => r.Plate == plate);

    /// <summary>Grava as malhas da laje; com tudo nulo, apaga a entrada.</summary>
    public static EditCommand SetSlab(SlabReinforcement value) =>
        new("edit.slabReinforcement", d =>
        {
            var list = d.SlabReinforcements.RemoveAll(r => r.Plate == value.Plate);
            if (value is not { BottomX: null, BottomY: null, TopX: null, TopY: null })
                list = list.Add(value);
            return d with { SlabReinforcements = list };
        }, value.Plate);
}
