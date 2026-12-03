# Catálogo de regras — EFD-Contribuições, leiaute 006 (versão 1, proposta)

Data: 2026-12-02. Estado: **proposto e implementado** (39 regras, `CatalogoRegras.Todas()`), derivado do Guia Prático EFD-Contribuições 1.35
(18/06/2021, SHA-256 60eace45…). Aprovação fiscal pendente (AG001). Nenhuma regra afirma
conformidade; resultados exigem revisão humana.

Páginas marcadas "a confirmar" são localizadas na implementação de cada regra (AG016–AG019),
pela pesquisa no próprio guia, e registradas aqui antes do aceite. Regra sem fonte confirmada
vale como `alerta` (constitution P1).

## Convenções

- Código `EFD.<grupo>.<nnn>`; versão da regra começa em 1 e muda a cada alteração de lógica.
- Severidade: `erro`, `alerta`, `informativo`. Categoria: `estrutural`, `cadastral`, `calculo`,
  `apuracao`, `cruzamento`.
- Dependências: se uma regra listada falhar com `erro` ou não for realizada, a dependente vira
  "não realizada" (`DEPENDENCY_FAILED`), sem ocorrência própria.
- Valores monetários em `decimal`, vírgula decimal; tolerância 0,01 por linha, salvo indicação.
- Registros sem esquema no arquivo de leiaute → regras de campo deles ficam não realizadas
  (`RECORD_SCHEMA_UNAVAILABLE`).

## Grupo ARQ — características do arquivo

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.ARQ.001 | erro | estrutural | Caracteres representáveis em ISO-8859-1, sem controle além de CR/LF. | Guia 1.35, Características do arquivo, p.33–34 | — |
| EFD.ARQ.002 | erro | estrutural | Toda linha termina em CRLF; sem linha vazia. | idem | — |
| EFD.ARQ.003 | erro | estrutural | Linha inicia e termina com `\|`; REG com 4 caracteres alfanuméricos. | idem | — |
| EFD.ARQ.004 | erro | estrutural | Primeira linha é 0000 (única) e última é 9999 (única). | Guia 1.35, Registros 0000 (p.66–67) e 9999 (p.416) | ARQ.001–003 |
| EFD.ARQ.005 | erro | estrutural | REG pertence a um bloco do leiaute (primeiro caractere); registros fora do esquema efd-006-v1 ficam em `notPerformed` (`RECORD_SCHEMA_UNAVAILABLE`) até a lista completa de registros entrar no esquema. | Esquema efd-006-v1 | ARQ.004, 0000.001 |

## Grupo BLC — blocos e hierarquia

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.BLC.001 | erro | estrutural | Blocos na ordem 0, A, C, D, F, I, M, P, 1, 9, todos presentes. | Guia 1.35, Organização do arquivo (a confirmar) | ARQ.005 |
| EFD.BLC.002 | erro | estrutural | Cada bloco abre com X001 e fecha com X990, uma vez cada. | idem | BLC.001 |
| EFD.BLC.003 | erro | estrutural | IND_MOV do X001: 0 exige registros além de abertura/encerramento; 1 proíbe. | Guia 1.35, registros X001 (a confirmar) | BLC.002 |
| EFD.BLC.004 | erro | estrutural | QTD_LIN do X990 = linhas do bloco, inclusive abertura e encerramento; no bloco 0, também o 0000. | Guia 1.35, registros X990 (a confirmar) | BLC.002 |
| EFD.BLC.005 | erro | estrutural | Registro filho aparece após o pai correspondente (ex.: C170 sob C100; M105 sob M100). | Esquema de leiaute (nível/pai) | BLC.002 |

## Grupo TOT — totalizadores do bloco 9

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.TOT.001 | erro | estrutural | Um 9900 por tipo presente (inclusive 9900, 9990, 9999), sem tipo ausente ou extra. | Guia 1.35, Registro 9900 (a confirmar) | ARQ.005 |
| EFD.TOT.002 | erro | estrutural | QTD_REG_BLC de cada 9900 = ocorrências do tipo. | idem | TOT.001 |
| EFD.TOT.003 | erro | estrutural | QTD_LIN_9 do 9990 = linhas do bloco 9, inclusive o 9999. | Guia 1.35, Registro 9990 (a confirmar) | BLC.002 |
| EFD.TOT.004 | erro | estrutural | QTD_LIN do 9999 = total de linhas do arquivo. | Guia 1.35, Registro 9999, p.416 | ARQ.004 |

## Grupo CMP — campos

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.CMP.001 | erro | estrutural | Quantidade de campos do registro = esquema. | Esquema de leiaute 006 | ARQ.005 |
| EFD.CMP.002 | erro | estrutural | Campo obrigatório (O) preenchido; campo não aplicável vazio quando exigido. | idem | CMP.001 |
| EFD.CMP.003 | erro | estrutural | Formato: datas DDMMAAAA válidas; numéricos com vírgula e casas decimais do esquema; tamanho máximo; numéricos sem separador de milhar. | idem | CMP.001 |
| EFD.CMP.004 | erro | estrutural | Valor dentro do domínio (ex.: IND_MOV 0/1; COD_INC_TRIB 1/2/3; IND_OPER 0/1; CST PIS/COFINS da tabela 4.3.3/4.3.4). | Guia 1.35, tabelas externas (a confirmar) | CMP.001 |

## Grupo 0000/CAD — abertura e cadastros

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.0000.001 | erro | estrutural | COD_VER e período mapeados para perfil de leiaute (`LayoutPolicy`); sem perfil → análise `unsupported`; COD_VER ou período ilegível → `failed`. | Guia 1.35, Registro 0000, p.66–67 | ARQ.004 |
| EFD.0000.002 | erro | estrutural | DT_INI e DT_FIN no mesmo mês; sem situação especial (IND_SIT_ESP vazio), DT_INI no dia 1 e DT_FIN no último dia. | idem | 0000.001 |
| EFD.0000.003 | erro | cadastral | CNPJ do 0000 com 14 posições e DV válido (inclusive CNPJ alfanumérico). | idem | 0000.001 |
| EFD.CAD.001 | erro | cadastral | CNPJ/CPF do 0140 e 0150 com DV válido. | Guia 1.35, Registros 0140/0150 (a confirmar) | CMP.003 |
| EFD.CAD.002 | erro | cadastral | COD_PART usado (ex.: C100) existe em 0150. | Guia 1.35, Registro 0150 (a confirmar) | CMP.002 |
| EFD.CAD.003 | erro | cadastral | COD_ITEM usado (ex.: C170) existe em 0200; UNID existe em 0190. | Guia 1.35, Registros 0190/0200 (a confirmar) | CMP.002 |
| EFD.CAD.004 | alerta | cadastral | COD_CTA usado existe em 0500. | Guia 1.35, Registro 0500 (a confirmar) | CMP.002 |
| EFD.CAD.005 | erro | cadastral | CNPJ do C010 corresponde a estabelecimento do 0140. | Guia 1.35, Registro C010 (a confirmar) | CAD.001 |

## Grupo DOC — documentos (bloco C)

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.DOC.001 | erro | calculo | Por item C170: VL_PIS = VL_BC_PIS × ALIQ_PIS/100 e VL_COFINS = VL_BC_COFINS × ALIQ_COFINS/100 (quando base em valor). | Guia 1.35, Registro C170 (a confirmar) | CMP.003 |
| EFD.DOC.002 | erro | calculo | C100 VL_PIS/VL_COFINS = soma dos C170 do documento. | Guia 1.35, Registros C100/C170 (a confirmar) | DOC.001 |
| EFD.DOC.003 | alerta | calculo | CST 01/02 com alíquota coerente com o regime do 0110 (básica 1,65/7,6 no não cumulativo). | Guia 1.35, Registro 0110 e tabela CST (a confirmar) | CMP.004 |
| EFD.DOC.004 | alerta | cadastral | CHV_NFE com 44 dígitos, DV válido e CNPJ/modelo/série/número coerentes com o C100. | Guia 1.35, Registro C100 (a confirmar) | CMP.003 |

## Grupo APU — apuração (bloco M)

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.APU.001 | erro | apuracao | M100/M500: VL_CRED = base × alíquota; VL_CRED_DISP = VL_CRED + ajustes acréscimo − redução − diferido; SLD_CRED = disponível − descontado. | Guia 1.35, Registros M100/M500 (a confirmar) | CMP.003 |
| EFD.APU.002 | erro | apuracao | Soma das bases dos M105/M505 = base do M100/M500 pai. | Guia 1.35, Registros M105/M505 (a confirmar) | APU.001 |
| EFD.APU.003 | erro | apuracao | M210/M610: VL_CONT_APUR = base ajustada × alíquota; VL_CONT_PER = apurada + acréscimos − reduções − diferida + diferida anterior. | Guia 1.35, Registros M210/M610 (a confirmar) | CMP.003 |
| EFD.APU.004 | erro | apuracao | M200/M600: total não cumulativo e cumulativo do período = soma dos M210/M610 por regime (COD_CONT 01–04/71 e 51–54/72); créditos descontados = soma dos M100/M500. COD_CONT fora dessas listas → `notPerformed` `COD_CONT_NOT_CLASSIFIED`. | Guia 1.35, Registros M200/M600 (a confirmar) | APU.001, APU.003 |
| EFD.APU.005 | erro | apuracao | M200/M600: a recolher = devida − retenções − outras deduções; total = não cumulativo + cumulativo. | idem | APU.004 |
| EFD.APU.006 | erro | apuracao | Soma dos M205/M605 por campo (08/12) = valor a recolher correspondente do M200/M600. | Guia 1.35, Registros M205/M605 (a confirmar) | APU.005 |

## Grupo CRZ — cruzamentos entre blocos

| Código | Sev. | Cat. | Verificação | Fonte | Dep. |
| --- | --- | --- | --- | --- | --- |
| EFD.CRZ.001 | alerta | cruzamento | Base dos M210/M610 ≈ soma das bases C170 com CST de débito (01–05). Só quando os blocos A, D, F, I e 1 estão sem dados; senão `notPerformed` `OUT_OF_SCOPE`. | Guia 1.35, orientações do bloco M (a confirmar) | DOC.001, APU.003 |
| EFD.CRZ.002 | alerta | cruzamento | Base dos M105/M505 ≈ soma das bases C170 com CST de crédito (50–66), com a mesma condição do CRZ.001. | idem | DOC.001, APU.002 |
| EFD.CRZ.003 | alerta | cruzamento | Regime do 0110 coerente com o bloco M (ex.: não cumulativo sem M210 cumulativo). | Guia 1.35, Registro 0110 (a confirmar) | CMP.004 |

## Transição dos códigos atuais

| Código atual (fluxo 1.0) | Novo código |
| --- | --- |
| CRLF_REQUIRED, EMPTY_LINE | EFD.ARQ.002 |
| INVALID_RECORD_DELIMITERS, INVALID_RECORD_CODE | EFD.ARQ.003 |
| CONTROL_CHARACTER_NOT_ALLOWED, SPED_ENCODING_NOT_SUPPORTED | EFD.ARQ.001 |
| OPENING_RECORD_MISSING/NOT_FIRST/DUPLICATED, CLOSING_RECORD_MISSING/NOT_LAST | EFD.ARQ.004 |
| DECLARED_LINE_COUNT_INVALID/MISMATCH | EFD.TOT.004 |
| DECLARED_LAYOUT_CODE_INVALID, EFD.LAYOUT_CONTEXT | EFD.0000.001 |
| EFD.0000.PERIOD, EFD.0000.REQUIRED | EFD.0000.002 / EFD.CMP.002 |
| EFD.LEXICAL_AND_ENVELOPE | EFD.ARQ.001–004 |

Limites técnicos do leitor (`SPED_FILE_TOO_LARGE`, `SPED_LINE_TOO_LONG`, `SPED_*_LIMIT_EXCEEDED`)
continuam códigos de falha técnica, não regras.

## Esquema de leiaute

`src/Api.Agente/Validacao/Leiaute/efd-contribuicoes-006.json` (AG016): por registro, nível, pai,
campos (nome, tipo C/N, tamanho, decimais, obrigatoriedade, domínio). Escopo inicial: registros
de abertura/encerramento de todos os blocos, 0000, 0001, 0100, 0110, 0140, 0150, 0190, 0200,
0500, C010, C100, C170, M100, M105, M200, M205, M210, M500, M505, M600, M605, M610, 9900, 9990,
9999. Demais registros: regras de campo não realizadas até entrarem no esquema.
