# Padrão de janela dos softwares (Nexotool e Datarestore)

Todos os softwares têm duas versões que fazem exatamente a mesma coisa: uma com a marca
**Nexotool** (distribuída pelo site nexotool.com.br) e outra com a marca **Datarestore**
(distribuída pelo repositório de cada software). Este padrão garante que eles pareçam um
conjunto: a **estrutura e as medidas são as mesmas nas duas marcas**; a marca troca só
cores, fontes, raios, sombra e logotipo.

Os valores estão em [`padrao-janela.json`](padrao-janela.json), que é a fonte única. Este
arquivo e o JSON são idênticos em `identidade-visual-nexo/padrao/` e
`datarestore-identidade-visual/padrao/`. Mudou um, mude o outro no mesmo dia.

## Estrutura da janela principal

```
┌──────────────────────────────────────────────────────────────── ─ □ ✕ ┐  cabeçalho 48 px
│ [logotipo negativo 24 px] │ Nome do programa                         │  (botões 46 × 34)
├════════════════════════════════════════════════════════════════════════┤  linha degradê 2 px
│ Nova versão 1.4.0 do X disponível (você usa a 1.3.2)  [Atualizar agora]│  faixa 40 px (só se houver)
├────────────┬───────────────────────────────────────────────────────────┤
│ menu 232 px│  Título da página 22/600                                  │
│ (só com 2+ │  ┌ cartão Entrada ──────────────────────────────────────┐ │  margem 24
│  seções)   │  └──────────────────────────────────────────────────────┘ │  16 entre cartões
│            │  ┌ cartão Progresso ────────────────────────────────────┐ │
│            │  └──────────────────────────────────────────────────────┘ │
│            │  ┌ cartão Resultados ───────────────────────────────────┐ │
│            │  └──────────────────────────────────────────────────────┘ │
├────────────┴───────────────────────────────────────────────────────────┤
│ Status atual                                       v1.3.2 · conta      │  rodapé 32 px
└────────────────────────────────────────────────────────────────────────┘
```

- **Tamanho**: abre com 1200 × 800 (no máximo 92% da tela), centralizada; mínimo 960 × 640.
- **Moldura**: sem a barra do Windows ("borda infinita"). O cabeçalho escuro vai de borda a
  borda e faz o papel da barra de título: arrastar move (com Aero Snap), dois cliques
  maximizam, bordas e cantos redimensionam (faixa de 6 px). No Windows 11 mantém cantos
  arredondados e sombra do sistema.
- **Barra de tarefas / Alt+Tab** mostram o nome e o ícone da marca.

## Elementos (iguais nas duas marcas)

| Elemento | Medida |
|---|---|
| Cabeçalho | 48 px, logotipo negativo com 24 px de altura a 16 px da borda, traço de 1 px, nome do programa |
| Botões da janela | 46 × 34 px no canto superior direito, ícone de 10 px com traço de 1,3 px; fechar fica vermelho no hover |
| Linha de destaque | 2 px, degradê da marca a 90° |
| Faixa de atualização | 40 px; "Atualizar agora", "O que mudou", "Depois" |
| Menu lateral | 232 px, itens de 40 px, ícones de 20 px |
| Conteúdo | margem 24; 16 do título ao primeiro cartão; 16 entre cartões |
| Cartão | padding 20; ordem Entrada → Progresso → Resultados |
| Formulário | coluna de rótulos de 150 px; 12 entre linhas |
| Controles | altura 36; botão com largura mínima 120; 10 entre botões |
| Barra de progresso | 8 px, raio 4, degradê da marca |
| Log | fonte mono 12, fundo escuro da marca, padding 12 |
| Tabela | linha 34, cabeçalho 38 |
| Rodapé | 32 px, fundo escuro; status à esquerda, versão e conta à direita |
| Diálogo | largura 480, linha de 3 px no topo, padding 24, botões à direita com o principal por último |

### Tamanhos de texto

| Papel | Tamanho / peso |
|---|---|
| Título da página | 22 / 600 |
| Título de diálogo | 16 / 600 |
| Subtítulo | 13,5 / 400 |
| Rótulo de campo e botão | 13 / 600 |
| Corpo | 13 / 400 |
| Tabela | 12,5 / 400 |
| Secundário (rodapé, resumo) | 12 / 400 |
| Dica | 11,5 / 400 |
| Rótulo de seção | 11 / 600, MAIÚSCULAS |

## O que muda por marca

| | Nexotool | Datarestore |
|---|---|---|
| Fonte de interface | Segoe UI Variable Text | IBM Plex Sans (TTF embutido) |
| Fonte de títulos | Segoe UI Variable Display | Montserrat (TTF embutido) |
| Fonte mono | Cascadia Mono | IBM Plex Mono (TTF embutido) |
| Cabeçalho e rodapé | Navy `#0B1733` | Noite `#041A40` (escuro `#0B0F15`) |
| Ação principal | Azul `#2563EB` | Azul Tecnologia `#0662E6` |
| Degradê | `#2563EB` → `#22D3EE` | `#0662E6` → `#00AEF6` |
| Fundo / superfície | `#F4F6FA` / `#FFFFFF` | `#F3F8FF` / `#FFFFFF` |
| Raio controle / cartão / diálogo | 8 / 12 / 10 | 12 / 20 / 16 |
| Sombra do cartão | nenhuma | azul-marinho suave |
| Logotipo do cabeçalho | `nexotool-horizontal-negativo.svg` | `logo-horizontal-compacto-negativo.svg` |
| Ícone do programa | `nexotool-app.ico` | `datarestore.ico` |

Valores completos (claro e escuro) em `padrao-janela.json`.

## Atualização automática (igual em todos)

1. 3 s depois de abrir e a cada 6 h o programa pergunta se há versão nova. Sem internet, não mostra nada.
2. Havendo, aparece a faixa de atualização. **Atualizar agora** baixa com barra de progresso, confere o SHA-256, fecha o programa, roda o instalador e reabre.
3. **Versão Nexotool**: consulta o manifesto assinado do site (`/api/atualizacoes/<Executavel>`), com releases `<produto>-vX.Y.Z` no repositório `win-portal`.
4. **Versão Datarestore**: consulta os releases públicos do repositório de downloads do próprio software (tag `vX.Y.Z`), com o mesmo arquivo de instalação e o SHA-256 do GitHub.

## Licença (só na marca Nexotool)

Decisão de 16/12/2026: a versão **Nexotool** só libera a janela com a conta do site Nexotool e licença ativa do
produto; a versão **Datarestore** abre livre (uso interno).

- Ativação pelo site, com o e-mail da conta e a chave da licença (`WIN-XXXX-XXXX-XXXX-XXXX`, em Minha conta),
  pelo contrato `/api/ativar` e `/api/revalidar` do site (`docs/CONTRATO-ATIVACAO.md` no `win-portal`).
- A licença volta assinada (Ed25519, chave pública do site) e fica no computador, cifrada, em
  `%LOCALAPPDATA%\Nexotool\Licencas\<produto>.dat`; revalida em segundo plano ao abrir e funciona sem internet
  por até 30 dias desde a última validação.
- Enquanto não está liberado, um painel cobre o menu e as páginas (cabeçalho e rodapé continuam visíveis);
  o rodapé mostra a situação da conta à direita.
- A licença é obtida no site com cupom (ADM → Cupons). O id do produto é o mesmo em `lib/products.js` e no banco do site.
- C# (WinForms e WPF): `janela.ExigirLicenca("<produto>")`; antes de uma operação protegida, conferir `janela.LicencaLiberada`.
- Python (PyQt5 ou PySide6): `janela.exigir_licenca("<produto>")`; conferir `janela.licenca_liberada`.
- Site: `NEXOTOOL_SITE` troca o endereço (só para testes).

## Uma versão, duas marcas

Cada software tem um único código. A marca é escolhida na compilação (`MARCA=nexotool` ou
`MARCA=datarestore`) e nunca por arquivo de configuração que o usuário possa trocar. O código
de tela só usa os nomes deste padrão (`cabecalho`, `acao`, `raio-controle`…), nunca uma cor
ou fonte escrita direto.

## Checklist de conformidade

- [ ] Janela sem a barra do Windows, 1200 × 800 inicial, 960 × 640 mínima
- [ ] Cabeçalho 48, linha 2, rodapé 32, botões da janela 46 × 34
- [ ] Faixa de atualização funcionando nas duas marcas
- [ ] Nenhuma cor, fonte ou raio fora de `padrao-janela.json`
- [ ] Controles com 36 px; coluna de rótulos de 150 px
- [ ] Tema claro e escuro testados nas duas marcas
- [ ] Ícone e logotipo da marca certa no executável, na janela e no instalador

## Implementações prontas

| Tecnologia | Onde | Situação |
|---|---|---|
| Python / PyQt5 ou PySide6 | [`python/marca_ui`](python/README.md) | Pronta (janela, tema claro/escuro, faixa de atualização, testes) |
| C# / WinForms | [`csharp/MarcaUi.WinForms`](csharp/README.md) | Pronta (janela, tema, faixa de atualização, diálogo, testes) |
| C# / WPF | [`csharp/MarcaUi.Wpf`](csharp/README.md#wpf) | Pronta (janela, tema claro/escuro ao vivo, estilos dos controles, faixa de atualização, diálogo) |
