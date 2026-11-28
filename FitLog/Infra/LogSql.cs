using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace FitLog.Infra;

// Registra num arquivo tudo o que o sistema executa no banco: o SQL, os parâmetros, o tempo,
// quantas linhas voltaram ou foram afetadas e os erros. Um arquivo por dia, na pasta logs ao lado do .exe
// (ex.: bin/Debug/net10.0/logs/sql-2026-11-28.log).
public static class LogSql
{
    private static readonly string Pasta = Path.Combine(AppContext.BaseDirectory, "logs");
    private static readonly object Trava = new();

    // Mede o tempo de um comando: Database chama Iniciar() antes e Registrar(...) depois
    public static Stopwatch Iniciar() => Stopwatch.StartNew();

    public static void Registrar(Stopwatch tempo, string sql, (string Nome, object? Valor)[] parametros, string resultado)
    {
        var texto = new StringBuilder();
        texto.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {resultado} ({tempo.ElapsedMilliseconds} ms)");
        texto.AppendLine(sql.Trim());
        foreach (var (nome, valor) in parametros)
            texto.AppendLine($"    :{nome} = {Valor(nome, valor)}");
        texto.AppendLine();
        Gravar(texto.ToString());
    }

    // Linhas avulsas, como o início e o fim de uma transação
    public static void Anotar(string mensagem)
    {
        Gravar($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {mensagem}{Environment.NewLine}{Environment.NewLine}");
    }

    private static string Valor(string nome, object? valor)
    {
        // A senha não vai para o log, nem como hash
        if (nome.Contains("senha", StringComparison.OrdinalIgnoreCase)) return "***";

        return valor switch
        {
            null => "NULL",
            string s => "'" + s + "'",
            DateTime d => d.TimeOfDay == TimeSpan.Zero ? $"DATE '{d:yyyy-MM-dd}'" : $"TIMESTAMP '{d:yyyy-MM-dd HH:mm:ss}'",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => valor.ToString() ?? ""
        };
    }

    private static void Gravar(string texto)
    {
        // O log nunca pode derrubar o sistema: se não conseguir gravar, só ignora
        try
        {
            lock (Trava)
            {
                Directory.CreateDirectory(Pasta);
                File.AppendAllText(Path.Combine(Pasta, $"sql-{DateTime.Now:yyyy-MM-dd}.log"), texto, Encoding.UTF8);
            }
        }
        catch { }
    }
}
