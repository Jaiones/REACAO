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

    /// <summary>Volta a barra à escolha automática.</summary>
    public static EditCommand Clear(int member) => Set(new MemberReinforcement(member));
}
