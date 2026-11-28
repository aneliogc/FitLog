using FitLog.Infra;
using System.Globalization;
using System.Net;
using System.Text;

namespace FitLog.Handlers;

// Relatórios:
//   R1 junção interna  – Histórico de cargas (a junção escrita por extenso: é a definição da view)
//   R2 junção externa  – Exercícios que você nunca fez (exercicio LEFT JOIN a view, sem correspondência)
//   R3 agrupamento     – Recordes por exercício (a view agrupada por exercício)
//   R4 HAVING          – Exercícios parados (o R3 filtrado pela data da última vez)
//   R5 subconsulta     – Treinos mais pesados (a view agrupada por treino, comparada com a média do usuário)
//
// Cada consulta tem dois filtros por parâmetro, para valer para todos os casos com um SQL só:
//   (:todos = 1 OR id_usuario = :id_usuario)      → todos os usuários (só o admin, sem escolher um usuário)
//                                                    ou um usuário só: o escolhido pelo admin, ou o próprio comum (regra 15)
//   (:filtrar = 0 OR data BETWEEN :de AND :ate)   → período opcional, escolhido na página
public static class RelatorioHandler
{
    private static readonly CultureInfo Brasil = new("pt-BR");

    // Formato: "texto", "data", "kg", "numero" ou "dias". SoTodos: a coluna só aparece quando são mostrados todos os usuários
    private record Coluna(string Nome, string Rotulo, string Formato, bool SoTodos = false);

    // Filtro: o filtro próprio do relatório, que aparece dentro do cartão: "exercicio", "grupo" ou null (sem filtro).
    // No SQL ele vira o parâmetro :id_exercicio ou :id_grupo, com 0 quando não há nada escolhido
    private record Relatorio(string Codigo, string Titulo, string Descricao, string Vazio, Coluna[] Colunas, string Sql, string? Filtro = null);

    private static readonly Relatorio[] Relatorios =
    [
        new("R1", "Histórico de cargas",
            "Cada série registrada, da mais recente para a mais antiga.",
            "Nenhuma série registrada.",
            [new("USUARIO", "Usuário", "texto", SoTodos: true), new("DATA", "Data", "data"), new("EXERCICIO", "Exercício", "texto"),
             new("NUMERO", "Série", "numero"), new("CARGA", "Carga", "kg"), new("REPETICOES", "Repetições", "numero")],
            """
            SELECT u.nome AS usuario, s.data, e.nome AS exercicio, e.tipo,
                   se.numero, se.carga, se.repeticoes
            FROM serie se
            JOIN sessao s    ON s.id_sessao    = se.id_sessao
            JOIN usuario u   ON u.id_usuario   = s.id_usuario
            JOIN exercicio e ON e.id_exercicio = se.id_exercicio
            WHERE (:todos = 1 OR s.id_usuario = :id_usuario)
              AND (:filtrar = 0 OR s.data BETWEEN :de AND :ate)
              AND (:id_exercicio = 0 OR se.id_exercicio = :id_exercicio)
            ORDER BY s.hora_inicio DESC, e.nome, se.numero
            """, Filtro: "exercicio"),

        new("R2", "Exercícios que você nunca fez",
            "Exercícios do catálogo sem nenhuma série registrada.",
            "Você já fez todos os exercícios do catálogo.",
            [new("EXERCICIO", "Exercício", "texto"), new("TIPO_TEXTO", "Tipo", "texto")],
            """
            SELECT e.nome AS exercicio,
                   CASE e.tipo WHEN 'PESO_CORPORAL' THEN 'Peso corporal' ELSE 'Carga' END AS tipo_texto
            FROM exercicio e
            LEFT JOIN vw_historico_series h
                   ON h.id_exercicio = e.id_exercicio
                  AND (:todos = 1 OR h.id_usuario = :id_usuario)
                  AND (:filtrar = 0 OR h.data BETWEEN :de AND :ate)
            WHERE h.id_exercicio IS NULL
              AND (:id_grupo = 0 OR EXISTS (
                      SELECT 1 FROM exercicio_grupo eg
                      WHERE eg.id_exercicio = e.id_exercicio AND eg.id_grupo = :id_grupo AND eg.papel = 'PRINCIPAL'))
            ORDER BY e.nome
            """, Filtro: "grupo"),

        new("R3", "Recordes por exercício",
            "A melhor série de cada exercício (a maior carga e as repetições feitas com ela), a carga média, o total de séries e de repetições e quando foi a última vez.",
            "Nenhuma série registrada.",
            [new("USUARIO", "Usuário", "texto", SoTodos: true), new("EXERCICIO", "Exercício", "texto"),
             new("CARGA_MAXIMA", "Maior carga", "kg"), new("REPETICOES_MELHOR_SERIE", "Repetições", "numero"),
             new("CARGA_MEDIA", "Carga média", "kg"), new("SERIES", "Séries", "numero"),
             new("REPETICOES", "Repetições totais", "numero"), new("ULTIMA_VEZ", "Última vez", "data")],
            """
            SELECT h.usuario, h.exercicio, h.tipo,
                   MAX(h.carga)                                               AS carga_maxima,
                   MAX(h.repeticoes) KEEP (DENSE_RANK LAST ORDER BY h.carga)  AS repeticoes_melhor_serie,
                   ROUND(AVG(h.carga), 2)                                     AS carga_media,
                   COUNT(*)                                                   AS series,
                   SUM(h.repeticoes)                                          AS repeticoes,
                   MAX(h.data)                                                AS ultima_vez
            FROM vw_historico_series h
            WHERE (:todos = 1 OR h.id_usuario = :id_usuario)
              AND (:filtrar = 0 OR h.data BETWEEN :de AND :ate)
              AND (:id_grupo = 0 OR EXISTS (
                      SELECT 1 FROM exercicio_grupo eg
                      WHERE eg.id_exercicio = h.id_exercicio AND eg.id_grupo = :id_grupo AND eg.papel = 'PRINCIPAL'))
            GROUP BY h.id_usuario, h.usuario, h.id_exercicio, h.exercicio, h.tipo
            ORDER BY h.usuario, h.exercicio
            """, Filtro: "grupo"),

        new("R4", "Exercícios parados",
            "Exercícios que você já fez, mas não faz há mais de 30 dias.",
            "Nenhum exercício parado há mais de 30 dias.",
            [new("USUARIO", "Usuário", "texto", SoTodos: true), new("EXERCICIO", "Exercício", "texto"),
             new("ULTIMA_VEZ", "Última vez", "data"), new("DIAS_PARADO", "Parado há", "dias")],
            """
            SELECT h.usuario, h.exercicio,
                   MAX(h.data)                   AS ultima_vez,
                   TRUNC(SYSDATE) - MAX(h.data)  AS dias_parado
            FROM vw_historico_series h
            WHERE (:todos = 1 OR h.id_usuario = :id_usuario)
              AND (:filtrar = 0 OR h.data BETWEEN :de AND :ate)
              AND (:id_grupo = 0 OR EXISTS (
                      SELECT 1 FROM exercicio_grupo eg
                      WHERE eg.id_exercicio = h.id_exercicio AND eg.id_grupo = :id_grupo AND eg.papel = 'PRINCIPAL'))
            GROUP BY h.id_usuario, h.usuario, h.id_exercicio, h.exercicio
            HAVING MAX(h.data) < TRUNC(SYSDATE) - 30
            ORDER BY ultima_vez
            """, Filtro: "grupo"),

        new("R5", "Treinos mais pesados",
            "Treinos com volume (soma de carga × repetições) acima da sua média.",
            "Nenhum treino acima da média ainda.",
            [new("USUARIO", "Usuário", "texto", SoTodos: true), new("DATA", "Data", "data"), new("TREINO", "Treino", "texto"),
             new("SERIES", "Séries", "numero"), new("VOLUME", "Volume", "kg")],
            """
            SELECT h.usuario, h.data, NVL(t.nome, 'Treino livre') AS treino,
                   COUNT(*)                       AS series,
                   SUM(h.carga * h.repeticoes)    AS volume
            FROM vw_historico_series h
            LEFT JOIN treino t ON t.id_treino = h.id_treino
            WHERE (:todos = 1 OR h.id_usuario = :id_usuario)
              AND (:filtrar = 0 OR h.data BETWEEN :de AND :ate)
              AND (:id_exercicio = 0 OR h.id_exercicio = :id_exercicio)
            GROUP BY h.id_usuario, h.usuario, h.id_sessao, h.data, h.hora_inicio, t.nome
            HAVING SUM(h.carga * h.repeticoes) > (
                SELECT AVG(volume_treino)
                FROM (
                    SELECT SUM(h2.carga * h2.repeticoes) AS volume_treino
                    FROM vw_historico_series h2
                    WHERE h2.id_usuario = h.id_usuario
                      AND (:filtrar = 0 OR h2.data BETWEEN :de AND :ate)
                      AND (:id_exercicio = 0 OR h2.id_exercicio = :id_exercicio)
                    GROUP BY h2.id_sessao
                )
            )
            ORDER BY volume DESC
            """, Filtro: "exercicio")
    ];

    // GET /relatorios
    // GET /relatorios?periodo=1&de=aaaa-mm-dd&ate=aaaa-mm-dd   (com o filtro de período)
    // GET /relatorios?usuario=                                  (admin: só um usuário)
    public static void Exibir(HttpListenerContext ctx)
    {
        var usuario = Autenticacao.ExigirLogin(ctx);
        if (usuario == null) return;

        var admin = usuario.Perfil == "ADMIN";

        // De quem são os dados: o comum vê sempre só os seus; o admin vê todos ou o usuário escolhido.
        // O "usuario" da URL só é aceito para o admin
        var idEscolhido = Http.Query(ctx, "usuario");
        var todos = admin && idEscolhido == "";
        var idUsuario = admin && idEscolhido != "" ? int.Parse(idEscolhido) : usuario.Id;

        // Período: padrão dos últimos 30 dias; só vale se a caixa estiver marcada e as datas forem válidas
        var de = DateTime.Today.AddDays(-30);
        var ate = DateTime.Today;
        var filtrar = Http.Query(ctx, "periodo") == "1"
            && DateTime.TryParseExact(Http.Query(ctx, "de"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out de)
            && DateTime.TryParseExact(Http.Query(ctx, "ate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out ate);
        if (!filtrar)
        {
            de = DateTime.Today.AddDays(-30);
            ate = DateTime.Today;
        }
        if (de > ate) (de, ate) = (ate, de);

        // Listas das caixas de seleção dos filtros dentro dos cartões
        var exercicios = Database.Consultar("SELECT id_exercicio AS id, nome FROM exercicio ORDER BY nome");
        var grupos = Database.Consultar("SELECT id_grupo AS id, nome FROM grupo_muscular ORDER BY nome");

        // O cartão que estava sendo filtrado volta aberto 
        var aberto = Http.Query(ctx, "aberto");

        var secoes = new StringBuilder();
        foreach (var r in Relatorios)
        {
            var parametros = new List<(string, object?)>
            {
                ("todos", todos ? 1 : 0),
                ("id_usuario", idUsuario),
                ("filtrar", filtrar ? 1 : 0),
                ("de", de),
                ("ate", ate)
            };

            // Filtro próprio do relatório; só entra na lista se o SQL dele usa o parâmetro
            var valorFiltro = r.Filtro == null ? "" : Http.Query(ctx, NomeFiltro(r));
            if (r.Filtro != null)
            {
                var id = int.TryParse(valorFiltro, out var n) ? n : 0;
                parametros.Add((r.Filtro == "exercicio" ? "id_exercicio" : "id_grupo", id));
            }

            var linhas = Database.Consultar(r.Sql, parametros.ToArray());

            // A coluna Usuário só faz sentido quando aparecem os dados de vários usuários
            var colunas = r.Colunas.Where(c => todos || !c.SoTodos).ToArray();
            var titulo = r.Codigo != "R2" ? r.Titulo
                       : todos ? "Exercícios que ninguém fez"
                       : admin ? "Exercícios que este usuário nunca fez"
                       : r.Titulo;

            // Cada relatório começa recolhido.
            var abrir = aberto == r.Codigo;
            secoes.Append($"""
                <section class="card mb-3">
                  <div class="card-header d-flex align-items-center cabecalho-expandir seta-expandir" role="button"
                       data-bs-toggle="collapse" data-bs-target="#relatorio-{r.Codigo}" aria-expanded="{(abrir ? "true" : "false")}">
                    <div class="flex-grow-1">
                      <h2 class="h5 mb-0 d-flex align-items-center gap-2">
                        {titulo}
                        <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
                          <path d="M3.5 6 8 10.5 12.5 6" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" />
                        </svg>
                      </h2>
                      <div class="small text-body-secondary">{r.Descricao}</div>
                    </div>
                  </div>
                  <div class="collapse{(abrir ? " show" : "")}" id="relatorio-{r.Codigo}">
                    <div class="card-body">
                      {FiltroDoRelatorio(r, valorFiltro, exercicios, grupos)}
                      {Tabela(linhas, colunas, r.Vazio)}
                    </div>
                  </div>
                </section>
                """);
        }

        Http.Html(ctx, Template.Pagina(ctx, "relatorios.html", new()
        {
            ["ESCOPO"] = !admin ? "Os relatórios mostram os seus treinos."
                       : todos ? "Mostrando os dados de todos os usuários."
                       : "Mostrando os dados do usuário escolhido.",
            ["FILTRO_USUARIO"] = admin ? FiltroUsuario(idEscolhido) : "",
            ["PERIODO_MARCADO"] = filtrar ? "checked" : "",
            ["DE"] = de.ToString("yyyy-MM-dd"),
            ["ATE"] = ate.ToString("yyyy-MM-dd"),
            ["PERIODO_ATUAL"] = filtrar
                ? $"Mostrando de {de:dd/MM/yyyy} a {ate:dd/MM/yyyy}."
                : "Mostrando todo o histórico.",
            ["RELATORIOS"] = secoes.ToString()
        }, "Relatórios"));
    }

    // Nome do filtro na URL: r1_filtro, r2_filtro...
    private static string NomeFiltro(Relatorio r) => r.Codigo.ToLower() + "_filtro";

    // Caixa de seleção + botão Filtrar dentro do cartão. O atributo form="filtros" liga os dois ao formulário
    // do topo da página: ao filtrar, vão juntos o usuário, o período e os filtros dos outros relatórios
    private static string FiltroDoRelatorio(Relatorio r, string valor,
                                            List<Dictionary<string, object?>> exercicios, List<Dictionary<string, object?>> grupos)
    {
        if (r.Filtro == null) return "";

        var lista = r.Filtro == "exercicio" ? exercicios : grupos;
        var todos = r.Filtro == "exercicio" ? "Todos os exercícios" : "Todos os grupos musculares";

        var opcoes = new StringBuilder();
        foreach (var item in lista)
        {
            var id = item["ID"]!.ToString();
            var selecionado = id == valor ? " selected" : "";
            opcoes.Append($"<option value=\"{id}\"{selecionado}>{WebUtility.HtmlEncode(item["NOME"]?.ToString())}</option>");
        }

        return $"""
            <div class="d-flex gap-2 mb-3">
              <select class="form-select form-select-sm w-auto" name="{NomeFiltro(r)}" form="filtros">
                <option value="">{todos}</option>
                {opcoes}
              </select>
              <button class="btn btn-sm btn-outline-primary" form="filtros" name="aberto" value="{r.Codigo}">Filtrar</button>
            </div>
            """;
    }

    // Caixa de seleção de usuário, só para o admin
    private static string FiltroUsuario(string idEscolhido)
    {
        var opcoes = new StringBuilder();
        foreach (var u in Database.Consultar("SELECT id_usuario, nome FROM usuario ORDER BY nome"))
        {
            var id = u["ID_USUARIO"]!.ToString();
            var selecionado = id == idEscolhido ? " selected" : "";
            opcoes.Append($"<option value=\"{id}\"{selecionado}>{WebUtility.HtmlEncode(u["NOME"]?.ToString())}</option>");
        }

        return $"""
            <div class="col-auto">
              <label class="form-label small mb-1" for="usuario">Usuário</label>
              <select class="form-select form-select-sm" id="usuario" name="usuario">
                <option value="">Todos os usuários</option>
                {opcoes}
              </select>
            </div>
            """;
    }

    // Monta a tabela só com as colunas escolhidas, com os rótulos e formatos de cada uma
    private static string Tabela(List<Dictionary<string, object?>> linhas, Coluna[] colunas, string vazio)
    {
        if (linhas.Count == 0)
            return $"<p class=\"text-body-secondary mb-0\">{vazio}</p>";

        var html = new StringBuilder();
        html.Append("<div class=\"table-responsive\"><table class=\"table table-sm table-striped mb-0\"><thead><tr>");
        foreach (var c in colunas)
            html.Append($"<th>{c.Rotulo}</th>");
        html.Append("</tr></thead><tbody>");

        foreach (var linha in linhas)
        {
            html.Append("<tr>");
            foreach (var c in colunas)
                html.Append($"<td>{Formatar(linha, c)}</td>");
            html.Append("</tr>");
        }

        html.Append("</tbody></table></div>");
        return html.ToString();
    }

    private static string Formatar(Dictionary<string, object?> linha, Coluna coluna)
    {
        var valor = linha[coluna.Nome];
        if (valor == null)
            return "<span class=\"text-body-secondary\">—</span>";

        // Nos exercícios de peso corporal a carga é sempre zero (gatilho G7)
        var pesoCorporal = linha.TryGetValue("TIPO", out var tipo) && tipo?.ToString() == "PESO_CORPORAL";
        if (coluna.Formato == "kg" && pesoCorporal)
            return "<span class=\"text-body-secondary\">-</span>";

        return coluna.Formato switch
        {
            "data" => ((DateTime)valor).ToString("dd/MM/yyyy"),
            "kg" => Convert.ToDecimal(valor).ToString("0.##", Brasil) + " kg",
            "numero" => Convert.ToDecimal(valor).ToString("0.##", Brasil),
            "dias" => Convert.ToDecimal(valor).ToString("0", Brasil) + " dias",
            _ => WebUtility.HtmlEncode(valor.ToString()) ?? ""
        };
    }
}
