namespace LeanBrowser.App;

static class Json
{
    static readonly System.Web.Script.Serialization.JavaScriptSerializer S = new() { MaxJsonLength = int.MaxValue };
    public static string Serialize(object o) => S.Serialize(o);
    public static Dictionary<string, object>? Obj(string json) { try { return S.Deserialize<Dictionary<string, object>>(json); } catch { return null; } }
    public static object? Any(string json) { try { return S.DeserializeObject(json); } catch { return null; } }
}
