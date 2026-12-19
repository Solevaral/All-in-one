using AllInOne.Core.Install;
using AllInOne.Core.Modules;
using AllInOne.Ui;

using static AllInOne.Core.HostText;

namespace AllInOne.Host.UI;

/// <summary>Действия над модулем из интерфейса: подтверждения, прогресс, ошибки.</summary>
internal static class ModuleOps
{
    private static ModuleManager Manager => App.Current.Manager;

    public static Task StartAsync(ModuleEntry entry) =>
        UiKit.RunAsync(() => Manager.StartAsync(entry), Fmt($"«{entry.Name}» не запустился"));

    public static Task StopAsync(ModuleEntry entry) =>
        UiKit.RunAsync(() => Manager.StopAsync(entry), Fmt($"«{entry.Name}» не остановился"));

    public static Task RestartAsync(ModuleEntry entry) =>
        UiKit.RunAsync(() => Manager.RestartAsync(entry), Fmt($"«{entry.Name}» не перезапустился"));

    public static Task InstallAsync(ModuleEntry entry) =>
        WithProgressAsync(entry, p => Manager.InstallAsync(entry, p), Fmt($"«{entry.Name}» не установился"));

    /// <summary>
    /// GitHub ограничил запросы — предложить «другой способ» (без API). Возвращает true, если пользователь согласился
    /// и способ включён: тогда операцию стоит повторить.
    /// </summary>
    public static async Task<bool> OfferWebFallbackAsync(string what)
    {
        if (Manager.GitHub.UseWeb) return false;
        var go = await Dialog.ConfirmAsync(Tr("Лимит запросов GitHub"),
            Fmt($"{what}: GitHub ограничил число запросов (60 в час без входа на один IP; при VPN или общем IP провайдера лимит делят все).\n\n") +
            Tr("Другой способ: версия берётся со страницы релизов, файл — по прямой ссылке, без лимита. ") +
            Tr("Контрольной суммы от GitHub в этом случае нет, проверяется только размер, загрузка идёт по HTTPS. ") +
            Tr("Способ действует до перезапуска All in One."),
            Tr("Скачать другим способом"), Tr("Отмена"));
        if (go)
        {
            Manager.GitHub.UseWeb = true;
            AllInOne.Core.Log.Info("GitHub: включён другой способ скачивания (без API)");
        }
        return go;
    }

    private static bool IsRateLimit(Exception ex) =>
        ex is AllInOne.Core.GitHub.GitHubException { Kind: AllInOne.Core.GitHub.GitHubErrorKind.RateLimit }
        || ex.InnerException is AllInOne.Core.GitHub.GitHubException { Kind: AllInOne.Core.GitHub.GitHubErrorKind.RateLimit };

    public static async Task UpdateAsync(ModuleEntry entry)
    {
        if (entry.Module.Status.IsActive)
        {
            var go = await Dialog.ConfirmAsync(Fmt($"Обновить «{entry.Name}»?"),
                Tr("Модуль будет остановлен, обновлён и запущен снова") +
                (entry.Context.Manifest.Category == "Сеть" ? Tr(", соединение прервётся.") : "."),
                Tr("Обновить"), Tr("Отмена"));
            if (!go) return;
        }
        await WithProgressAsync(entry, p => Manager.UpdateAsync(entry, p), Fmt($"«{entry.Name}» не обновился"));
    }

    public static async Task UninstallAsync(ModuleEntry entry)
    {
        var choice = await Dialog.ShowAsync(Fmt($"Удалить «{entry.Name}»?"),
            Tr("Модуль будет остановлен, папка программы удалена."),
            Tr("Удалить, сохранить настройки"), Tr("Удалить вместе с настройками"), Tr("Отмена"));
        if (choice is < 0 or 2) return;
        await UiKit.RunAsync(() => Manager.UninstallAsync(entry, removeData: choice == 1), Fmt($"«{entry.Name}» не удалился"));
    }

    public static async Task WithProgressAsync(ModuleEntry entry, Func<IProgress<InstallProgress>, Task> action, string errorTitle)
    {
        var app = App.Current;
        var progress = new Progress<InstallProgress>(p => app.ReportProgress(entry.Id, p));
        app.ReportProgress(entry.Id, new InstallProgress(Tr("Подготовка…")));
        try
        {
            try
            {
                await action(progress);
            }
            catch (Exception ex) when (IsRateLimit(ex))
            {
                app.ReportProgress(entry.Id, null);
                if (!await OfferWebFallbackAsync(errorTitle)) return;
                app.ReportProgress(entry.Id, new InstallProgress(Tr("Подготовка…")));
                await UiKit.RunAsync(() => action(progress), errorTitle);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                await UiKit.RunAsync(() => Task.FromException(ex), errorTitle);
            }
        }
        finally
        {
            app.ReportProgress(entry.Id, null);
        }
    }
}
