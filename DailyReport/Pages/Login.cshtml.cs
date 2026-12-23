using DailyReport.Models.Security;
using DailyReport.Services.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DailyReport.Pages
{
    public class LoginModel : PageModel
    {
        private readonly UserAccountService _accounts;

        public LoginModel(UserAccountService accounts)
        {
            _accounts = accounts;
        }

        [BindProperty]
        public string Login { get; set; } = string.Empty;

        [BindProperty]
        public string Password { get; set; } = string.Empty;

        [BindProperty]
        public string? ReturnUrl { get; set; }

        public string? Error { get; set; }

        public IActionResult OnGet(string? returnUrl = null)
        {
            if (!_accounts.IsAdminSetupCompleted())
            {
                return RedirectToPage("/SetupAdmin");
            }

            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToLocal(returnUrl);
            }

            ReturnUrl = returnUrl;
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!_accounts.IsAdminSetupCompleted())
            {
                return RedirectToPage("/SetupAdmin");
            }

            var account = _accounts.Authenticate(Login, Password);
            if (account is null)
            {
                Error = "Неверный логин или пароль.";
                return Page();
            }

            await AuthCookieHelper.SignInAsync(HttpContext, account);

            if (!string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl))
            {
                return LocalRedirect(ReturnUrl);
            }

            return account.Role switch
            {
                UserRole.Admin => Redirect("/admin"),
                UserRole.Guard => Redirect("/kpp/"),
                _ => Redirect("/")
            };
        }

        private IActionResult RedirectToLocal(string? returnUrl)
        {
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return LocalRedirect(returnUrl);
            }

            return Redirect("/");
        }
    }
}
