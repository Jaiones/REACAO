# Galpão: rigidez lateral da telha no gerador (02/01/2027)

- O gerador de galpão ganhou o campo "Rigidez lateral da telha nas terças" (kN/m por m), vazio por padrão. Com valor, grava `AnalysisSettings.SheetingLateralStiffness` e a P-Delta passa a contar a telha como mola lateral das terças.
- Sem valor padrão, porque a rigidez depende da telha e da fixação (fabricante ou ensaio). O aviso do módulo longo aponta para o campo; com valor, o resumo mostra a nota do valor informado.
- Motivo: no galpão de 40 m com 2 naves, a terça Ue comprimida flamba de lado sem a telha (Motor). Com 1.000 kN/m por m, as 6 combinações fecham.
- Teste: `ShedLongBayWarningTests.Sheeting_stiffness_is_typed_by_the_user_and_goes_to_the_analysis`.
