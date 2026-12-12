# Privacy Policy — Save Tool Manager

Last updated: 12 December 2026 · [Português abaixo](#política-de-privacidade--save-tool-manager)

Save Tool Manager is a free, open-source application that backs up and restores your own game saves and trophy data on your console. This policy explains what the application does with your data.

## Summary

- The developer of Save Tool Manager does not operate any server and does not receive, collect, store or sell any of your data.
- Your backups go only to the destinations you choose: the console's own storage, a USB drive, an FTP server you configure, or your own Google Drive, OneDrive or Dropbox account.
- The application contains no advertising, no analytics and no tracking.

## Data the application handles

**Backups.** A backup is a ZIP file with your game save or trophy data. Its name contains the game's identifier, the save's name, and the date and time of the backup. Trophy backups contain the trophy data of the console account they were taken from.

**Cloud storage accounts (optional).** If you link Google Drive, OneDrive or Dropbox, you sign in and approve access on the provider's own page, on your phone or computer. The application never sees your password. It receives an access authorization from the provider and stores it only on your console, so that you do not have to link again. It does not read your name, e-mail address or profile.

**FTP (optional).** If you configure an FTP server, its address, user name and password are stored only on your console and are sent only to that server.

**Logs.** The application writes technical logs on your console for troubleshooting. They stay on the console and are not transmitted.

## What the application can access in your cloud storage

The application requests the narrowest access each provider offers:

- **Google Drive:** only the files the application itself created (`drive.file`). It cannot see your other files.
- **OneDrive:** only the application's own folder (`Files.ReadWrite.AppFolder`), plus permission to stay linked (`offline_access`).
- **Dropbox:** only the application's own folder ("Apps/Save Tool Manager"), to list, read and write the backup files in it.

In that folder the application uploads backups, lists them, and downloads the one you choose to restore. It does not share your files with anyone and does not access anything else in your account.

## Connections the application makes

- To the cloud storage provider or FTP server you linked, when you back up, restore or open the services screen.
- To GitHub (`api.github.com`), to check whether a new version of Save Tool Manager is available. No personal data is sent in this request.

As with any internet connection, these services see your IP address. Their handling of data is governed by their own privacy policies: [Google](https://policies.google.com/privacy), [Microsoft](https://privacy.microsoft.com/privacystatement), [Dropbox](https://www.dropbox.com/privacy), [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).

## Google user data

Save Tool Manager's use of information received from Google APIs adheres to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements. Data obtained through Google APIs is used only to store and retrieve your own backups, is not transferred to anyone, and is not used for advertising or to train AI models.

## Keeping and deleting your data

- Backups in your cloud storage or FTP server stay there until you delete them. You can delete them at any time in the provider's own website or application.
- "Unlink account" in the application removes the saved authorization from your console. For Google Drive and Dropbox it also revokes the authorization at the provider.
- You can revoke the application's access at any time in your account settings: [Google](https://myaccount.google.com/permissions), [Microsoft](https://account.live.com/consent/Manage), [Dropbox](https://www.dropbox.com/account/connected_apps).
- What the application stores on the console (settings, saved authorizations, logs and local backups) is kept in the folder `/data/SaveToolManager` and can be deleted there.

## Children

The application is not directed at children and does not knowingly collect data from anyone.

## Changes

Changes to this policy are published on this page, with the date above updated.

## Contact

Questions about this policy: open an issue at <https://github.com/Phoenixx1202/Save-Tool-Manager/issues>.

---

# Política de Privacidade — Save Tool Manager

Última atualização: 12 de dezembro de 2026

O Save Tool Manager é um aplicativo gratuito e de código aberto que faz backup e restauração dos seus próprios saves de jogos e dados de troféus no seu console. Esta política explica o que o aplicativo faz com os seus dados.

## Resumo

- O desenvolvedor do Save Tool Manager não opera nenhum servidor e não recebe, coleta, armazena nem vende nenhum dado seu.
- Seus backups vão apenas para os destinos que você escolhe: o armazenamento do próprio console, um pendrive, um servidor FTP configurado por você, ou a sua própria conta do Google Drive, OneDrive ou Dropbox.
- O aplicativo não tem publicidade, estatísticas de uso nem rastreamento.

## Dados que o aplicativo manipula

**Backups.** Um backup é um arquivo ZIP com o save do jogo ou os dados de troféus. O nome do arquivo contém o identificador do jogo, o nome do save e a data e hora do backup. Backups de troféus contêm os dados de troféus da conta do console de onde foram tirados.

**Contas de armazenamento na nuvem (opcional).** Ao vincular Google Drive, OneDrive ou Dropbox, você entra e aprova o acesso na página do próprio provedor, no seu celular ou computador. O aplicativo nunca vê a sua senha. Ele recebe do provedor uma autorização de acesso e a guarda apenas no seu console, para que você não precise vincular de novo. Ele não lê seu nome, e-mail nem perfil.

**FTP (opcional).** Se você configurar um servidor FTP, o endereço, o usuário e a senha ficam guardados apenas no seu console e são enviados apenas a esse servidor.

**Registros.** O aplicativo grava registros técnicos no console para diagnóstico de problemas. Eles ficam no console e não são transmitidos.

## O que o aplicativo pode acessar no seu armazenamento na nuvem

O aplicativo pede o acesso mais restrito que cada provedor oferece:

- **Google Drive:** apenas os arquivos que o próprio aplicativo criou (`drive.file`). Ele não enxerga os seus outros arquivos.
- **OneDrive:** apenas a pasta do próprio aplicativo (`Files.ReadWrite.AppFolder`), mais a permissão para continuar vinculado (`offline_access`).
- **Dropbox:** apenas a pasta do próprio aplicativo ("Aplicativos/Save Tool Manager"), para listar, ler e gravar os arquivos de backup nela.

Nessa pasta o aplicativo envia backups, lista os existentes e baixa o que você escolher restaurar. Ele não compartilha seus arquivos com ninguém e não acessa mais nada na sua conta.

## Conexões que o aplicativo faz

- Com o provedor de armazenamento ou servidor FTP que você vinculou, ao fazer backup, restaurar ou abrir a tela de serviços.
- Com o GitHub (`api.github.com`), para verificar se há uma versão nova do Save Tool Manager. Nenhum dado pessoal é enviado nessa consulta.

Como em qualquer conexão de internet, esses serviços veem o seu endereço IP. O tratamento de dados por eles segue as políticas de privacidade de cada um: [Google](https://policies.google.com/privacy), [Microsoft](https://privacy.microsoft.com/privacystatement), [Dropbox](https://www.dropbox.com/privacy), [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).

## Dados de usuários do Google

O uso que o Save Tool Manager faz das informações recebidas das APIs do Google segue a [Política de Dados do Usuário dos Serviços de API do Google](https://developers.google.com/terms/api-services-user-data-policy), incluindo os requisitos de Uso Limitado. Os dados obtidos pelas APIs do Google são usados apenas para guardar e recuperar os seus próprios backups, não são transferidos a ninguém e não são usados para publicidade nem para treinar modelos de IA.

## Guarda e exclusão dos seus dados

- Os backups no seu armazenamento na nuvem ou servidor FTP ficam lá até você apagá-los. Você pode apagá-los a qualquer momento no site ou aplicativo do próprio provedor.
- "Desvincular conta" no aplicativo remove do console a autorização guardada. No Google Drive e no Dropbox, também revoga a autorização no provedor.
- Você pode revogar o acesso do aplicativo a qualquer momento nas configurações da sua conta: [Google](https://myaccount.google.com/permissions), [Microsoft](https://account.live.com/consent/Manage), [Dropbox](https://www.dropbox.com/account/connected_apps).
- O que o aplicativo guarda no console (configurações, autorizações salvas, registros e backups locais) fica na pasta `/data/SaveToolManager` e pode ser apagado lá.

## Crianças

O aplicativo não é direcionado a crianças e não coleta conscientemente dados de ninguém.

## Alterações

Alterações nesta política são publicadas nesta página, com a data acima atualizada.

## Contato

Dúvidas sobre esta política: abra uma issue em <https://github.com/Phoenixx1202/Save-Tool-Manager/issues>.
