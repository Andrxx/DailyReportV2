using DailyReport.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DailyReport.Pages
{
    public class SetupAdminModel : PageModel
    {
        private readonly UserAccountService _accounts;

        public SetupAdminModel(UserAccountService accounts)
        {
            _accounts = accounts;
        }

        [BindProperty]
        public string Password { get; set; } = string.Empty;

        [BindProperty]
        public string ConfirmPassword { get; set; } = string.Empty;

        public string? Error { get; set; }

        public IActionResult OnGet()
        {
            if (_accounts.IsAdminSetupCompleted())
            {
                return RedirectToPage("/Login");
            }

            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (_accounts.IsAdminSetupCompleted())
            {
                return RedirectToPage("/Login");
            }

            if (!_accounts.TrySetInitialAdminPassword(Password, ConfirmPassword, out var error))
            {
                Error = error;
                return Page();
            }

            var admin = _accounts.GetInitialAdmin();
            if (admin is not null)
            {
                await AuthCookieHelper.SignInAsync(HttpContext, admin);
            }

            return Redirect("/admin");
        }
    }
}
