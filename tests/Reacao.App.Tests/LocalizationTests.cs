using System.ComponentModel;
using Reacao.App.Localization;
using Xunit;

namespace Reacao.App.Tests;

public class LocalizationTests
{
    [Fact]
    public void Both_languages_have_the_same_keys()
    {
        var pt = Localizer.KeysOf("pt-BR").ToHashSet();
        var en = Localizer.KeysOf("en-US").ToHashSet();
        Assert.Empty(pt.Except(en));
        Assert.Empty(en.Except(pt));
    }

    // EN-US completo (v1.0): nenhum texto em inglês ficou em português; só o nome do programa leva acento.
    [Fact]
    public void English_texts_are_not_left_in_portuguese() =>
        Assert.All(Localizer.TableOf("en-US"), kv =>
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(kv.Value.Replace("Reação", ""), "[ãõçÃÕÇ]|ção|ções"), $"en-US: {kv.Key} = {kv.Value}"));

    [Fact]
    public void No_text_is_empty()
    {
        foreach (var lang in Localizer.Languages)
            Assert.All(Localizer.TableOf(lang), kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"{lang}: {kv.Key}"));
    }

    [Fact]
    public void Placeholders_match_between_languages()
    {
        var pt = Localizer.TableOf("pt-BR");
        var en = Localizer.TableOf("en-US");
        foreach (var (key, text) in pt)
        {
            static string Slots(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).OrderBy(x => x));
            Assert.Equal(Slots(text), Slots(en[key]));
        }
    }

    [Fact]
    public void Switching_language_changes_texts_and_notifies()
    {
        var l = new Localizer();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)l).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Análise", l["tab.analysis"]);
        l.SetLanguage("en-US");
        Assert.Equal("Analysis", l["tab.analysis"]);
        Assert.Contains("Item[]", changed);
        l.NextLanguage();
        Assert.Equal("pt-BR", l.Language);
    }

    [Fact]
    public void Unknown_language_falls_back_to_portuguese_and_missing_key_is_visible()
    {
        var l = new Localizer("fr-FR");
        Assert.Equal("pt-BR", l.Language);
        Assert.Equal("[nao.existe]", l["nao.existe"]);
    }

    [Fact]
    public void Format_uses_arguments() =>
        Assert.Equal("Previsto para a v0.4 (roteiro).", new Localizer().Format("status.planned", "0.4"));
}
