namespace DailyReport.Services.Security
{
    /// <summary>
    /// Подтверждение права редактирования порционника в пределах текущего
    /// пользовательского контура (scoped в Blazor Server = один circuit).
    /// Пароль вводится один раз на доске; переход на страницу редактирования
    /// не спрашивает его повторно. При перезагрузке страницы контур создаётся
    /// заново и пароль запрашивается снова.
    /// </summary>
    public sealed class PortionEditSession
    {
        public bool IsUnlocked { get; private set; }

        public void Unlock() => IsUnlocked = true;
    }
}
