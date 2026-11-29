# FitLog

Sistema web para praticantes de musculação planejarem e registrarem seus treinos e acompanharem a evolução das cargas.

Trabalho prático de **Banco de Dados I** e **Laboratório de Banco de Dados I** – CEFET-MG, Engenharia de Computação, 2º semestre de 2026.

## Tecnologias

- **C#** (.NET 10), aplicação de console
- **`System.Net.HttpListener`** como servidor web, em `http://localhost:8080/`
- **Oracle Autonomous Database**, acessado com o pacote `Oracle.ManagedDataAccess.Core` (ODP.NET) e conexão por wallet
- **HTML** em arquivos de template, com **Bootstrap 5** pelo CDN

## Como executar

### Pré-requisitos

- [.NET SDK 10](https://dotnet.microsoft.com/download)
- Wallet do Oracle Autonomous Database extraída em `C:\Wallet_ECBDT` (veja "Conexão com o banco", abaixo)
- Banco criado com `Scripts/FitLog_Estrutura.sql` (tabelas, view, índices e gatilhos) e, opcionalmente, povoado com `Scripts/FitLog_Insert.sql` (apaga tudo e cadastra dados de exemplo; senha de todos os usuários: `senha123`)

### Conexão com o banco

O sistema se conecta ao Oracle Autonomous Database por meio de uma **wallet**: uma pasta com os arquivos de configuração e os certificados da conexão (`tnsnames.ora`, `sqlnet.ora`, `cwallet.sso` e outros).

1. **Wallet.** Baixe a wallet do banco (no console da Oracle Cloud, em *Database connection → Download wallet*, ou com o arquivo fornecido pelo professor) e extraia o .zip em `C:\Wallet_ECBDT`. O código procura a wallet nessa pasta (`OracleConfiguration.TnsAdmin` e `WalletLocation`, em `FitLog/Infra/Database.cs`); para usar outra pasta, troque os dois caminhos ali. A conexão usa o serviço `ecbdt_high`, definido no `tnsnames.ora` da wallet. A wallet não deve ir para o repositório.

2. **Usuário e senha.** Eles não ficam no código: são lidos das variáveis de ambiente `FITLOG_DB_USUARIO` e `FITLOG_DB_SENHA`. Defina as duas uma vez no terminal:

   ```
   setx FITLOG_DB_USUARIO "seu_usuario"
   setx FITLOG_DB_SENHA "sua_senha"
   ```

   Depois, feche e abra de novo o Visual Studio ou o terminal, para que ele enxergue as variáveis. Se alguma estiver faltando, o sistema para com uma mensagem dizendo qual definir.

### Rodando

Pelo Visual Studio, abra `FitLog.slnx` e execute o projeto. Pelo terminal:

```
cd FitLog
dotnet run
```

Acesse `http://localhost:8080/` no navegador.

### Primeiro administrador

Toda conta criada pela tela de cadastro tem o perfil **COMUM**.

- Se o banco foi povoado com `Scripts/FitLog_Insert.sql`, já existe o administrador `admin` (senha `senha123`).
- Senão, cadastre uma conta e promova-a pelo SQL Developer:

  ```sql
  UPDATE usuario SET perfil = 'ADMIN' WHERE login = 'seu_login';
  COMMIT;
  ```

  Saia do sistema e entre de novo para o novo perfil valer.

Depois disso, um administrador pode promover outras contas pela tela **Usuários** ("Elevar permissão").

## Estrutura do repositório

```
FitLog/                     ← raiz do repositório
├── FitLog.slnx
├── README.md
├── DER_TP1.svg / .pdf      ← diagrama entidade-relacionamento (DIA)
├── Relatorio_FitLog.md     ← relatório do trabalho prático
├── Scripts/
│   ├── FitLog_Estrutura.sql  ← tabelas, view, índices e gatilhos
│   └── FitLog_Insert.sql     ← apaga tudo e cadastra dados de exemplo
└── FitLog/                 ← projeto C#
    ├── Program.cs           ← servidor HttpListener e rotas separadas por GET e POST
    ├── Infra/
    │   ├── Http.cs          ← envio de HTML, redirecionamento e leitura de formulários
    │   ├── Database.cs      ← conexão com o Oracle, consultas e comandos com parâmetros, transações
    │   ├── Erros.cs         ← tradução dos erros do Oracle para mensagens amigáveis
    │   ├── Template.cs      ← montagem das páginas a partir dos templates e menu por perfil
    │   ├── Senha.cs         ← hash de senha com PBKDF2 (salt aleatório)
    │   ├── Autenticacao.cs  ← sessões em memória, cookie de login e proteção das rotas
    │   └── LogSql.cs        ← registro de todo SQL executado
    ├── Handlers/            ← uma classe por tabela ou área do sistema
    └── Templates/           ← layout.html e um arquivo .html por página, com marcadores {{CHAVE}}
```

Cada requisição passa por quatro camadas: o `Program.cs` recebe, o `switch` de rotas escolhe o handler, o handler executa o SQL pela classe `Database` e devolve o HTML montado pela classe `Template`.

Todo comando que o sistema executa no banco é registrado em `logs/sql-AAAA-MM-DD.log`, na pasta do executável (por exemplo, `FitLog/bin/Debug/net10.0/logs/`), com o SQL, os parâmetros, o tempo e o resultado. A senha nunca aparece no log.

## Perfis

| Perfil | O que pode fazer |
| --- | --- |
| **COMUM** | Ativar um plano predefinido ou personalizado, criar planos personalizados, montar treinos avulsos, registrar os treinos realizados com suas séries e ver os relatórios. Vê e altera apenas os próprios dados. |
| **ADMIN** | Tudo o que o comum faz, mais manter o catálogo de grupos musculares e exercícios, os planos predefinidos, os perfis dos usuários e montar planos personalizados para os usuários. Nos relatórios, vê os dados de todos os usuários ou de um usuário escolhido. |

## Modelo de dados

O modelo conceitual foi feito na ferramenta DIA (também disponível em [PDF](DER_TP1.pdf)):

![DER do FitLog](DER_TP1.svg)

O banco tem 10 tabelas: `usuario`, `grupo_muscular`, `exercicio`, `exercicio_grupo`, `plano`, `usuario_plano`, `treino`, `treino_exercicio`, `sessao` e `serie`, além da view `vw_historico_series`, base dos relatórios. As regras de negócio ficam no banco, em restrições, índices únicos e 8 gatilhos; o sistema mostra ao usuário a mensagem de erro do Oracle.
