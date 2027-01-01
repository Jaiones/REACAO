using System.Globalization;
using System.Reflection;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Configurações do concreto do projeto, as mesmas da janela "Configurações do concreto": <c>Opcoes</c> são chaves
/// <c>concrete.*</c> de <see cref="ConcreteCriteriaKeys"/> (com ou sem o prefixo; valor vazio volta ao padrão), gravadas em
/// todos os critérios de concreto; <c>NaoLinearidade</c> (NBR 6118:2023, 15.7.3) com os fatores opcionais; <c>TorcaoReduzida</c>
/// das vigas (14.6.6.2); <c>FlechaViga</c> e <c>FlechaParede</c> (L/, Tabela 13.3); <c>LajesSemContinuidade</c>;
/// <c>TorcaoLaje</c>; <c>NoRigido</c> e <c>PilarAlongado</c> do nó viga–pilar. As barras de concreto sem critério são ligadas
/// ao do tipo delas, como no botão da janela. O que vier nulo fica como está.
/// </summary>
public sealed record ConcreteCriteriaOp(
    IReadOnlyDictionary<string, string?>? Opcoes = null,
    bool? NaoLinearidade = null, double? FatorViga = null, double? FatorPilar = null, double? FatorLaje = null,
    bool? TorcaoReduzida = null, double? FlechaViga = null, double? FlechaParede = null,
    bool? LajesSemContinuidade = null, double? TorcaoLaje = null, bool? NoRigido = null, bool? PilarAlongado = null) : ProposalOperation
{
    private static readonly HashSet<string> Keys = typeof(ConcreteCriteriaKeys)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToHashSet(StringComparer.Ordinal);

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var after = Apply(d);
        var changes = new List<ProposalChange>();
        foreach (var (key, _) in Options())
        {
            changes.Add(new($"concreto, {key}", ConcreteSettingsEdits.Value(d, key) ?? "padrão", ConcreteSettingsEdits.Value(after, key) ?? "padrão"));
        }

        string Stiff(ConcreteStiffness? s) => s is null ? "desligada" : $"viga {N(s.Beam)}, pilar {N(s.Column)}, laje {N(s.Slab)}";
        if (NaoLinearidade is not null)
            changes.Add(new("não linearidade física (15.7.3)", Stiff(ConcreteSettingsEdits.Stiffness(d)), Stiff(ConcreteSettingsEdits.Stiffness(after))));
        if (TorcaoReduzida is not null)
            changes.Add(new("torção das vigas a 15 % (14.6.6.2)", YesNo(ConcreteSettingsEdits.HasReducedBeamTorsion(d)), YesNo(ConcreteSettingsEdits.HasReducedBeamTorsion(after))));
        if (FlechaViga is not null)
            changes.Add(new("flecha total das vigas, L/", Ratio(ConcreteSettingsEdits.BeamDeflection(d)), Ratio(ConcreteSettingsEdits.BeamDeflection(after))));
        if (FlechaParede is not null)
            changes.Add(new("flecha das vigas depois da parede, L/", Ratio(ConcreteSettingsEdits.BeamDeflection(d, true)), Ratio(ConcreteSettingsEdits.BeamDeflection(after, true))));
        if (LajesSemContinuidade is not null)
            changes.Add(new("lajes sem continuidade com as vigas", Maybe(ConcreteSettingsEdits.HingedSlabs(d)), Maybe(ConcreteSettingsEdits.HingedSlabs(after))));
        if (TorcaoLaje is not null)
            changes.Add(new("fator de torção das lajes", ConcreteSettingsEdits.SlabTwist(d) is { } a ? N(a) : "—", ConcreteSettingsEdits.SlabTwist(after) is { } b ? N(b) : "—"));
        if (NoRigido is not null)
            changes.Add(new("nó viga–pilar: trecho rígido", YesNo(d.Analysis.RigidJoints), YesNo(after.Analysis.RigidJoints)));
        if (PilarAlongado is not null)
            changes.Add(new("nó viga–pilar: pilar alongado com faixa efetiva", YesNo(d.Analysis.FlexibleWideColumns), YesNo(after.Analysis.FlexibleWideColumns)));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        Apply(d);
        return new EditCommand("edit.concreteOptions", Apply, Math.Max(1, Options().Count));
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.GetCultureInfo("pt-BR"));
    private static string YesNo(bool v) => v ? "sim" : "não";
    private static string Maybe(bool? v) => v is null ? "variam" : YesNo(v.Value);
    private static string Ratio(double? r) => r is { } v ? N(v) : "não verifica";

    /// <summary>Opções com a chave completa; recusa a que não existe.</summary>
    private Dictionary<string, string?> Options()
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (raw, value) in Opcoes ?? new Dictionary<string, string?>())
        {
            var key = raw.Trim();
            if (!key.StartsWith("concrete.", StringComparison.Ordinal))
                key = "concrete." + key;
            if (!Keys.Contains(key))
                throw new ProposalException($"Opção do concreto \"{raw}\" desconhecida."
                    + (ProposalNames.Closest(key, Keys, 3) is { Count: > 0 } near ? $" Você quis dizer {string.Join(", ", near)}?" : ""));
            result[key] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        return result;
    }

    private ModelDocument Apply(ModelDocument d)
    {
        var options = Options();
        if ((FatorViga ?? FatorPilar ?? FatorLaje) is not null && NaoLinearidade != true)
            throw new ProposalException("Os fatores da não linearidade física só valem com naoLinearidade: true.");
        if (options.Count == 0 && NaoLinearidade is null && TorcaoReduzida is null && FlechaViga is null && FlechaParede is null
            && LajesSemContinuidade is null && TorcaoLaje is null && NoRigido is null && PilarAlongado is null)
            throw new ProposalException("Informe ao menos uma configuração do concreto (opcoes, naoLinearidade, flechaViga, ...).");
        var factors = new ConcreteStiffness(FatorViga ?? 0.4, FatorPilar ?? 0.8, FatorLaje ?? ConcreteSettingsEdits.SlabFactor);
        if (factors.Beam is <= 0 or > 1 || factors.Column is <= 0 or > 1 || factors.Slab is <= 0 or > 1)
            throw new ProposalException("Os fatores da rigidez (15.7.3) vão de 0 (exclusive) a 1: viga 0,4 (0,5 com As' = As), pilar 0,8, laje 0,3.");
        if (!factors.WithinNorm)
            throw new ProposalException("Fator acima do que a NBR 6118 15.7.3 aceita (viga até 0,5, pilar até 0,8, laje até 0,3): a rigidez sairia contra a segurança.");
        foreach (var (name, ratio) in new[] { ("flechaViga", FlechaViga), ("flechaParede", FlechaParede) })
        {
            if (ratio is { } r && r is not (0 or (>= 100 and <= 5000)))
                throw new ProposalException($"{name} é o denominador do limite L/ (de 100 a 5000; 0 = não verifica): 250 é L/250.");
        }

        if (TorcaoLaje is { } t && t is <= 0 or > 1)
            throw new ProposalException("torcaoLaje vai de 0 (exclusive) a 1.");
        var concrete = d.Members.Values.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete).ToList();
        if (concrete.Count == 0 && ConcreteSettingsEdits.Criteria(d).Count == 0)
            throw new ProposalException("O modelo não tem barras nem critérios de concreto: lance as peças de concreto antes.");

        var next = CriterionEdits.LinkByRole(concrete.Where(m => m.Criterion is null).Select(m => m.Id).ToList(),
            [MaterialKind.CastInPlaceConcrete, MaterialKind.PrecastConcrete]).Apply(d);
        if (options.Count > 0)
        {
            if (ConcreteSettingsEdits.Criteria(next).Count == 0)
                throw new ProposalException("Não há critério de concreto para gravar as opções (só lajes): lance uma barra de concreto antes.");
            next = ConcreteSettingsEdits.SetOptions(options).Apply(next);
            foreach (var c in ConcreteSettingsEdits.Criteria(next))
            {
                try
                {
                    ConcreteCriteria.FromOptions(c.Options ?? new Dictionary<string, string>());
                }
                catch (FormatException e)
                {
                    throw new ProposalException(e.Message);
                }
            }
        }

        if (NaoLinearidade is { } nl)
            next = ConcreteSettingsEdits.SetPhysicalNonlinearity(nl, nl ? factors : null).Apply(next);
        if (TorcaoReduzida is { } tr)
            next = ConcreteSettingsEdits.SetReducedBeamTorsion(tr).Apply(next);
        if (FlechaViga is { } fv)
            next = ConcreteSettingsEdits.SetBeamDeflection(fv == 0 ? null : fv).Apply(next);
        if (FlechaParede is { } fp)
            next = ConcreteSettingsEdits.SetBeamDeflection(fp == 0 ? null : fp, afterWall: true).Apply(next);
        if (LajesSemContinuidade is { } h)
            next = ConcreteSettingsEdits.SetHingedSlabs(h).Apply(next);
        if (TorcaoLaje is { } tl)
            next = ConcreteSettingsEdits.SetSlabTwist(tl).Apply(next);
        if (NoRigido is not null || PilarAlongado is not null)
            next = CriteriaEdits.SetBeamColumnJoints(NoRigido, PilarAlongado).Apply(next);
        return next;
    }
}
