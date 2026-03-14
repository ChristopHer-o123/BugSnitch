using Combo_BugSnitch.BuisnessLogic.Global;

namespace Combo_BugSnitch.BuisnessLogic.Model;

public enum LogFormat { DotNet, JavaScript }

public record WatcherProfile(string Selector, Global.System SystemId, LogFormat LogFormat, string DisplayName);
