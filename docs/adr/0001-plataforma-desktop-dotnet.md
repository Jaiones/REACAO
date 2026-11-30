# ADR 0001 — Aplicativo desktop em .NET com Avalonia

- **Situação:** aceita
- **Data:** 29/11/2026

## Contexto

A primeira ideia era um webapp com cálculo no navegador. Modelos grandes, análise não linear e o túnel de vento esbarram nos limites do navegador: memória do WebAssembly, ausência de bibliotecas numéricas otimizadas e processos longos numa aba.

## Decisão

- Aplicativo desktop em .NET, com interface em Avalonia (Windows, Mac e Linux).
- Núcleo de cálculo em C#, sem dependência de interface, reutilizado pelo futuro add-in do Revit.
- Distribuição pelo GitHub Releases, com atualização automática.

## Consequências

- O cálculo usa toda a memória e os núcleos da máquina.
- A integração com o Revit compartilha o mesmo núcleo.
- Exige instalação; a interface precisa ser testada nos três sistemas.
