# MM Remoto: alterações em relação ao RustDesk

Base: RustDesk 1.5.5 (commit `c8fcee5`). Licença AGPL-3.0, igual à do RustDesk.

Para ver tudo: `git diff c8fcee5 -- . ":(exclude)libs/hbb_common"`

## Como reaplicar numa versão nova do RustDesk

1. Juntar a versão nova neste ramo. As cores, os contatos e o crédito ficam em `flutter/lib/mm_marca.dart`, que não existe no RustDesk e não dá conflito.
2. Conflito esperado: `libs/hbb_common`, que aqui é pasta comum e lá é submódulo.
3. Conferir a tabela abaixo, compilar pelo `mm-remoto.yml` e ver as fotos geradas pelo teste.

## Marca e servidor (dezembro/2026, já em uso)

| Arquivo | O que | Motivo |
|---|---|---|
| `libs/hbb_common/src/config.rs` | Nome interno `MMRemoto`, servidor e chave pública da MM | Programa próprio, sem misturar com o RustDesk |
| `src/common.rs`, `src/lang.rs`, `src/tray.rs` | Nome mostrado "MM Remoto" | O nome interno não pode ter espaço |
| `src/platform/windows.rs` | `rustdesk.exe` vira `MMRemoto.exe`; fabricante MM | Serviço e desinstalação coerentes |
| `src/ui_session_interface.rs` | Conectar com o catálogo logado | O servidor gratuito não troca chave pelo login |
| `flutter/lib/models/ab_model.dart`, `flutter/lib/common/widgets/address_book.dart` | Grupos do catálogo | Organizar os PCs por cliente |
| `res/`, `Cargo.toml`, `libs/portable/Cargo.toml`, `flutter/windows/runner/` | Ícones e nome do arquivo | Marca |
| `.github/workflows/mm-remoto.yml` | Compilação só do Windows x64 | Pacote da MM |

## Fase 2: visual nível 1 (29/12/2026)

| Arquivo | O que | Motivo |
|---|---|---|
| `flutter/lib/mm_marca.dart` (novo) | Cores, contatos, crédito e série | Um lugar só |
| `flutter/lib/common.dart` | Tema claro e escuro com as cores da MM; botão principal laranja | Visual aprovado |
| `flutter/lib/desktop/pages/desktop_home_page.dart` | "Seu ID", destaque de ID e senha, cartões de aviso; crédito sai do topo | Visual aprovado; o crédito está no Sobre |
| `flutter/lib/desktop/pages/connection_page.dart`, `flutter/lib/common/widgets/connection_page_title.dart` | Cartão "Acessar outro computador" e bolinha verde | Visual aprovado |
| `flutter/lib/common/widgets/peers_view.dart`, `peer_tab_page.dart` | Lista vazia sem a carinha triste; aba escolhida em azul | Visual aprovado |
| `flutter/lib/desktop/pages/desktop_setting_page.dart` | Tela Sobre; destaque legível no escuro | Contatos da MM, licença e código-fonte |
| `flutter/lib/desktop/pages/server_page.dart` | Faixa do técnico conectado em azul da MM | Tirar o azul-turquesa |
| `flutter/lib/desktop/pages/install_page.dart` | Link da licença | Apontava para o site do RustDesk |
| `flutter/lib/desktop/widgets/tabbar_widget.dart` | Cores das abas e nome | Tema |
| `flutter/assets/logo.png`, `logo_dark.png` | Logo original; letras brancas no escuro | O `.gitignore` ignora PNG: incluir com `git add -f` |
| `src/lang/pt_BR.rs` | Textos em português | Textos aprovados |
| `src/platform/windows.rs` | Desinstalar remove os atalhos "MM Remoto" | A chave do PC fica, para poder cadastrar de novo |
| `flutter/assets/mm_serie.txt`, `mm-remoto.yml` | Série da MM em cada pacote | Todas as versões se chamam 1.5.5 |
| `mm_teste/fotos.ps1` | Teste e fotos em máquina descartável | Não instalar no PC de ninguém |

Não mudou: servidor, chaves, senhas, protocolo, permissões, aceite de conexão, serviço, nome interno e pastas de configuração.

## Série da MM

É o número da execução do `mm-remoto.yml`: sempre cresce e não se repete. Aparece no Sobre e, no PC instalado, em `data\flutter_assets\assets\mm_serie.txt`. Valor 0 é código sem compilação oficial. Não renomeie o `mm-remoto.yml`, porque a contagem recomeçaria.

## Atualizador MM (protótipo, 29/12/2026)

`mm_atualizador/` e `mm_instalador/` são programas à parte: não mudam o código do MM Remoto. Só em teste, com chaves de teste geradas em cada execução de `.github/workflows/mm-atualizador.yml`.
