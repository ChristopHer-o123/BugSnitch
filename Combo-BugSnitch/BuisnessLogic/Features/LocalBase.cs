using Combo_BugSnitch.BuisnessLogic.Model;

namespace Combo_BugSnitch.BuisnessLogic.Features;

public class LocalBase
{
    public static string? GetRepoPath(ErrorEvent errorEvent)
    {
        switch (errorEvent.SystemId)
        {
            case Global.System.ComboServer:
                return @"C:\code\Combo\Combo.Api";
            case Global.System.ComboClient:
                return @"C:\code\Combo\Combo";
            case Global.System.Bostadsregistret:
                return @"C:\code\Combo\Bostadsregistret";
            default:
                return @"C:\code\Combo\Combo.Api";
        }
    }
}