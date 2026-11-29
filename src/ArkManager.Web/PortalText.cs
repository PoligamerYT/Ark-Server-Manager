using System.Globalization;
using ArkManager.Core;
using Microsoft.AspNetCore.Localization;

namespace ArkManager.Web;

public sealed class PortalText(ManagerOptions options, ILogger<PortalText> logger)
{
    private readonly LegacyLocalization legacy = new(options, logger);

    public string Setting(string property, string fallback) => CultureInfo.CurrentUICulture.Name == "en" ? fallback : legacy.Setting(property, 0) ?? fallback;
    public string? SettingHelp(string property) => legacy.Setting(property, 1);
    public string Format(string message, params object?[] arguments) => string.Format(CultureInfo.CurrentCulture, this[message], arguments);
    public static string DayName(DayOfWeek day) => CultureInfo.CurrentUICulture.DateTimeFormat.GetDayName(day);
    public static IReadOnlyList<(string Culture, string Name)> Languages { get; } =
    [
        ("en", "English"), ("en-AU", "English (Australia)"), ("de-DE", "Deutsch"), ("es", "Español"),
        ("fr-FR", "Français"), ("pt-BR", "Português (Brasil)"), ("ru-RU", "Русский"),
        ("tr-TR", "Türkçe"), ("zh-CN", "简体中文")
    ];
    public static IReadOnlyList<string> Cultures { get; } = Languages.Select(language => language.Culture).ToArray();
    private static readonly IReadOnlyDictionary<string, string[]> ExtraLabels = LoadExtraLabels();

    public static string? LegacyCulture(string culture) => culture.ToUpperInvariant() switch
    {
        "EN-US" => "en",
        "ES-ES" => "es",
        _ => Cultures.FirstOrDefault(candidate => candidate.Equals(culture, StringComparison.OrdinalIgnoreCase))
    };

    public static RequestLocalizationOptions RequestOptions(string defaultCulture)
    {
        var options = new RequestLocalizationOptions().SetDefaultCulture(LegacyCulture(defaultCulture) ?? "en")
            .AddSupportedCultures(Cultures.ToArray()).AddSupportedUICultures(Cultures.ToArray());
        options.RequestCultureProviders = [new CookieRequestCultureProvider()];
        return options;
    }

    public string this[string english]
    {
        get
        {
            var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (language is "es" or "pt" && Labels.TryGetValue(english, out var translation))
                return language == "es" ? translation.Spanish : translation.Portuguese;
            var index = language switch { "de" => 0, "fr" => 1, "ru" => 2, "tr" => 3, "zh" => 4, "es" => 5, "pt" => 6, _ => -1 };
            return index >= 0 && ExtraLabels.TryGetValue(english, out var alternatives) && index < alternatives.Length ? alternatives[index] : english;
        }
    }

    private static Dictionary<string, string[]> LoadExtraLabels()
    {
        var labels = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var name in new[] { "PortalLocales.txt", "WorkshopLocales.txt" })
        {
            using var resource = typeof(PortalText).Assembly.GetManifestResourceStream("ArkManager.Web." + name)
                ?? throw new InvalidOperationException("Portal language resource is missing.");
            using var reader = new StreamReader(resource);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var columns = line.Split('|');
                if (columns.Length is not (6 or 8))
                    throw new InvalidDataException("Portal language resource has an invalid translation row.");
                labels[columns[0]] = columns[1..];
            }
        }
        return labels;
    }
    private static readonly Dictionary<string, (string Spanish, string Portuguese)> Labels = new(StringComparer.Ordinal)
    {
        ["Language"] = ("Idioma", "Idioma"),
        ["Apply language"] = ("Aplicar idioma", "Aplicar idioma"),
        ["Sign in"] = ("Iniciar sesión", "Entrar"),
        ["Sign out"] = ("Cerrar sesión", "Sair"),
        ["Sign in again"] = ("Volver a iniciar sesión", "Entrar novamente"),
        ["Session ended"] = ("Sesión finalizada", "Sessão encerrada"),
        ["Administrator password"] = ("Contraseña de administrador", "Senha de administrador"),
        ["Username"] = ("Usuario", "Usuário"),
        ["Current password"] = ("Contraseña actual", "Senha atual"),
        ["New password"] = ("Nueva contraseña", "Nova senha"),
        ["Confirm new password"] = ("Confirmar nueva contraseña", "Confirmar nova senha"),
        ["Change password"] = ("Cambiar contraseña", "Alterar senha"),
        ["Return to manager"] = ("Volver al administrador", "Voltar ao gerenciador"),
        ["Password changed. Sign in with your new password."] = ("Contraseña actualizada. Inicia sesión con la nueva contraseña.", "Senha alterada. Entre com a nova senha."),
        ["The password was incorrect."] = ("La contraseña es incorrecta.", "A senha está incorreta."),
        ["Check the current password and confirm a new password of 12–256 characters."] =
            ("Revisa la contraseña actual y confirma una contraseña nueva de 12 a 256 caracteres.", "Confira a senha atual e confirme uma nova senha de 12 a 256 caracteres."),
        ["SERVER PROFILES"] = ("PERFILES DE SERVIDOR", "PERFIS DE SERVIDOR"),
        ["New profile"] = ("Nuevo perfil", "Novo perfil"),
        ["No profiles yet"] = ("Aún no hay perfiles", "Nenhum perfil cadastrado"),
        ["Import server"] = ("Importar servidor", "Importar servidor"),
        ["Manager settings"] = ("Ajustes del administrador", "Configurações do gerenciador"),
        ["Manager connected"] = ("Administrador conectado", "Gerenciador conectado"),
        ["Workspace"] = ("Espacio de trabajo", "Área de trabalho"),
        ["Servers"] = ("Servidores", "Servidores"),
        ["Administration"] = ("Administración", "Administração"),
        ["Configuration"] = ("Configuración", "Configuração"),
        ["Mods"] = ("Mods", "Mods"),
        ["Console"] = ("Consola", "Console"),
        ["Backups"] = ("Copias de seguridad", "Backups"),
        ["Scheduler"] = ("Programación", "Agendador"),
        ["Activity"] = ("Actividad", "Atividade"),
        ["Players and tribes"] = ("Jugadores y tribus", "Jogadores e tribos"),
        ["Metrics"] = ("Métricas", "Métricas"),
        ["Game data"] = ("Datos del juego", "Dados do jogo"),
        ["Application data"] = ("Datos de la aplicación", "Dados do aplicativo"),
        ["Server roots"] = ("Directorios raíz de servidores", "Diretórios raiz dos servidores"),
        ["Backup destination"] = ("Destino de copias de seguridad", "Destino dos backups"),
        ["Cluster storage"] = ("Almacenamiento del clúster", "Armazenamento do cluster"),
        ["Game data library"] = ("Biblioteca de datos del juego", "Biblioteca de dados do jogo"),
        ["Discord notifications"] = ("Notificaciones de Discord", "Notificações do Discord"),
        ["Email notifications"] = ("Notificaciones por correo", "Notificações por e-mail"),
        ["Access"] = ("Acceso", "Acesso"),
        ["Unavailable"] = ("No disponible", "Indisponível"),
        ["Switch theme"] = ("Cambiar tema", "Alternar tema"),
        ["Start server"] = ("Iniciar servidor", "Iniciar servidor"),
        ["Stop server"] = ("Detener servidor", "Parar servidor"),
        ["Restart server"] = ("Reiniciar servidor", "Reiniciar servidor"),
        ["Save profile"] = ("Guardar perfil", "Salvar perfil"),
        ["Profile name"] = ("Nombre del perfil", "Nome do perfil"),
        ["Cancel"] = ("Cancelar", "Cancelar"),
        ["Server configuration"] = ("Configuración del servidor", "Configuração do servidor"),
        ["Save configuration"] = ("Guardar configuración", "Salvar configuração"),
        ["Configuration file"] = ("Archivo de configuración", "Arquivo de configuração"),
        ["Raw editor"] = ("Editor de texto", "Editor de texto"),
        ["Find setting"] = ("Buscar ajuste", "Buscar configuração"),
        ["Process history"] = ("Historial del proceso", "Histórico do processo"),
        ["Refresh readings"] = ("Actualizar métricas", "Atualizar métricas"),
        ["Saved players and tribes"] = ("Jugadores y tribus guardados", "Jogadores e tribos salvos"),
        ["Refresh saves"] = ("Actualizar datos guardados", "Atualizar dados salvos"),
        ["Player access lists"] = ("Listas de acceso de jugadores", "Listas de acesso de jogadores"),

    };
}
