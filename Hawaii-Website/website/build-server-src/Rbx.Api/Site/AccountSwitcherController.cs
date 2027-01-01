using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class AccountSwitcherController : ControllerBase
{
    [HttpPost("/_h/apis/account-switcher/v1/getLoggedInUsersMetadata")]
    public object LoggedInUsers()
    {
        if (Request.Cookies.ContainsKey(SessionCookies.AccountsCookie))
            SessionCookies.ClearRemembered(HttpContext);
        return new {
            encrypted_users_data_blob = "",
            logged_in_users_metadata = Array.Empty<object>(),
            active_user_id = HttpContext.CurrentUserOrNull()?.Id.ToString() ?? "",
            removed_user_metadata = (object?)null
        };
    }

    [HttpPost("/_h/apis/account-switcher/v1/switch")]
    public IActionResult Switch() => throw ApiException.Forbidden(1, "Sign in with your username and password.");
}
