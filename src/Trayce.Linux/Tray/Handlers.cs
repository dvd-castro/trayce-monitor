using System.Text;
using Tmds.DBus.Protocol;
using Trayce.Core;

namespace Trayce.Linux.Tray;

internal static class Names
{
    public const string ItemPath = "/StatusNotifierItem", MenuPath = "/MenuBar";
    public const string SniIface = "org.kde.StatusNotifierItem", MenuIface = "com.canonical.dbusmenu";
    public const string WatcherName = "org.kde.StatusNotifierWatcher", WatcherPath = "/StatusNotifierWatcher";
    public const string PropsIface = "org.freedesktop.DBus.Properties";

    // A interface SEM o metodo Activate: o GNOME so espera o duplo clique quando ele existe (portao do Artur, decisao (a)).
    public static readonly ReadOnlyMemory<byte> SniXml = Encoding.UTF8.GetBytes("""
<interface name="org.kde.StatusNotifierItem">
  <property name="Category" type="s" access="read"/><property name="Id" type="s" access="read"/>
  <property name="Title" type="s" access="read"/><property name="Status" type="s" access="read"/>
  <property name="WindowId" type="u" access="read"/><property name="IconName" type="s" access="read"/>
  <property name="IconPixmap" type="a(iiay)" access="read"/><property name="OverlayIconName" type="s" access="read"/>
  <property name="OverlayIconPixmap" type="a(iiay)" access="read"/><property name="AttentionIconName" type="s" access="read"/>
  <property name="AttentionIconPixmap" type="a(iiay)" access="read"/><property name="AttentionMovieName" type="s" access="read"/>
  <property name="ToolTip" type="(sa(iiay)ss)" access="read"/><property name="ItemIsMenu" type="b" access="read"/>
  <property name="Menu" type="o" access="read"/>
  <property name="XAyatanaLabel" type="s" access="read"/><property name="XAyatanaLabelGuide" type="s" access="read"/>
  <property name="XAyatanaOrderingIndex" type="u" access="read"/>
  <property name="IconThemePath" type="s" access="read"/><property name="IconAccessibleDesc" type="s" access="read"/><property name="AttentionAccessibleDesc" type="s" access="read"/>
  <method name="ContextMenu"><arg type="i" name="x" direction="in"/><arg type="i" name="y" direction="in"/></method>
  <method name="SecondaryActivate"><arg type="i" name="x" direction="in"/><arg type="i" name="y" direction="in"/></method>
  <method name="Scroll"><arg type="i" name="delta" direction="in"/><arg type="s" name="orientation" direction="in"/></method>
  <signal name="NewTitle"/><signal name="NewIcon"/><signal name="NewAttentionIcon"/><signal name="NewOverlayIcon"/><signal name="NewToolTip"/>
  <signal name="NewStatus"><arg type="s" name="status"/></signal>
  <signal name="XAyatanaNewLabel"><arg type="s" name="label"/><arg type="s" name="guide"/></signal>
</interface>
""");

    public static readonly ReadOnlyMemory<byte> MenuXml = Encoding.UTF8.GetBytes("""
<interface name="com.canonical.dbusmenu">
  <property name="Version" type="u" access="read"/><property name="TextDirection" type="s" access="read"/>
  <property name="Status" type="s" access="read"/><property name="IconThemePath" type="as" access="read"/>
  <method name="GetLayout"><arg type="i" name="parentId" direction="in"/><arg type="i" name="recursionDepth" direction="in"/><arg type="as" name="propertyNames" direction="in"/><arg type="u" name="revision" direction="out"/><arg type="(ia{sv}av)" name="layout" direction="out"/></method>
  <method name="GetGroupProperties"><arg type="ai" name="ids" direction="in"/><arg type="as" name="propertyNames" direction="in"/><arg type="a(ia{sv})" name="properties" direction="out"/></method>
  <method name="GetProperty"><arg type="i" name="id" direction="in"/><arg type="s" name="name" direction="in"/><arg type="v" name="value" direction="out"/></method>
  <method name="Event"><arg type="i" name="id" direction="in"/><arg type="s" name="eventId" direction="in"/><arg type="v" name="data" direction="in"/><arg type="u" name="timestamp" direction="in"/></method>
  <method name="EventGroup"><arg type="a(isvu)" name="events" direction="in"/><arg type="ai" name="idErrors" direction="out"/></method>
  <method name="AboutToShow"><arg type="i" name="id" direction="in"/><arg type="b" name="needUpdate" direction="out"/></method>
  <method name="AboutToShowGroup"><arg type="ai" name="ids" direction="in"/><arg type="ai" name="updatesNeeded" direction="out"/><arg type="ai" name="idErrors" direction="out"/></method>
  <signal name="ItemsPropertiesUpdated"><arg type="a(ia{sv})" name="updatedProps"/><arg type="a(ias)" name="removedProps"/></signal>
  <signal name="LayoutUpdated"><arg type="u" name="revision"/><arg type="i" name="parent"/></signal>
  <signal name="ItemActivationRequested"><arg type="i" name="id"/><arg type="u" name="timestamp"/></signal>
</interface>
""");

    public static void ReplyEmpty(MethodContext ctx) { var w = ctx.CreateReplyWriter(null); ctx.Reply(w.CreateMessage()); }
}

/// <summary>org.kde.StatusNotifierItem em /StatusNotifierItem: propriedades, Introspect e metodos sem efeito.</summary>
internal sealed class ItemHandler(TrayState state, string title) : IPathMethodHandler
{
    private static readonly string[] Props =
    [
        "Category", "Id", "Title", "Status", "WindowId", "IconName", "IconPixmap", "OverlayIconName", "OverlayIconPixmap",
        "AttentionIconName", "AttentionIconPixmap", "AttentionMovieName", "ToolTip", "ItemIsMenu", "Menu",
        "XAyatanaLabel", "XAyatanaLabelGuide", "XAyatanaOrderingIndex", "IconThemePath", "IconAccessibleDesc", "AttentionAccessibleDesc",
    ];

    public string Path => Names.ItemPath;
    public bool HandlesChildPaths => false;

    public ValueTask HandleMethodAsync(MethodContext ctx)
    {
        var req = ctx.Request;
        string iface = req.InterfaceAsString ?? "", member = req.MemberAsString ?? "";
        switch (iface, member)
        {
            case ("org.freedesktop.DBus.Introspectable", "Introspect"):
                ctx.ReplyIntrospectXml(new[] { IntrospectionXml.DBusIntrospectable, IntrospectionXml.DBusProperties, Names.SniXml }, Array.Empty<string>());
                return default;
            case (Names.PropsIface, "Get"):
            {
                var r = req.GetBodyReader(); r.ReadString(); string name = r.ReadString();
                if (!Array.Exists(Props, p => p == name)) { ctx.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "no such property"); return default; }
                var w = ctx.CreateReplyWriter("v"); WriteProp(ref w, name); ctx.Reply(w.CreateMessage());
                return default;
            }
            case (Names.PropsIface, "GetAll"):
            {
                var w = ctx.CreateReplyWriter("a{sv}");
                var d = w.WriteDictionaryStart();
                foreach (var p in Props) { Wire.Entry(ref w, p); WriteProp(ref w, p); }
                w.WriteDictionaryEnd(d);
                ctx.Reply(w.CreateMessage());
                return default;
            }
            case (Names.PropsIface, "Set"):
                ctx.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", "read-only");
                return default;
            case (Names.SniIface, "ContextMenu" or "Activate" or "SecondaryActivate" or "Scroll"):
                Names.ReplyEmpty(ctx); // sem acao na v0: o menu abre pelo clique (ItemIsMenu), o painel pelo item do menu
                return default;
            default:
                ctx.ReplyUnknownMethodError();
                return default;
        }
    }

    private void WriteProp(ref MessageWriter w, string name)
    {
        switch (name)
        {
            case "Category": w.WriteVariantString("ApplicationStatus"); break;
            case "Id": w.WriteVariantString("trayce-monitor"); break;
            case "Title": w.WriteVariantString(state.Title); break;
            case "Status": w.WriteVariantString(state.Status); break;
            case "WindowId": w.WriteVariantUInt32(0); break;
            case "IconThemePath": case "AttentionAccessibleDesc": w.WriteVariantString(""); break;
            case "IconAccessibleDesc": w.WriteVariantString(state.Title); break; // frase para o leitor de tela (Orca)
            case "IconName": case "OverlayIconName": case "AttentionIconName": case "AttentionMovieName": w.WriteVariantString(""); break;
            case "IconPixmap": Wire.VariantHeader(ref w, "a(iiay)"); Wire.Pixmaps(ref w, state.Pixmaps); break;
            case "OverlayIconPixmap": case "AttentionIconPixmap": Wire.VariantHeader(ref w, "a(iiay)"); Wire.Pixmaps(ref w, []); break;
            case "ToolTip":
                Wire.VariantHeader(ref w, "(sa(iiay)ss)"); w.WriteStructureStart(); w.WriteString(""); Wire.Pixmaps(ref w, []); w.WriteString(title); w.WriteString(state.Title);
                break;
            case "ItemIsMenu": w.WriteVariantBool(true); break;
            case "Menu": w.WriteVariantObjectPath(Names.MenuPath); break;
            case "XAyatanaLabel": w.WriteVariantString(state.Label); break;
            case "XAyatanaLabelGuide": w.WriteVariantString("100%"); break;
            case "XAyatanaOrderingIndex": w.WriteVariantUInt32(0); break;
        }
    }
}

/// <summary>com.canonical.dbusmenu em /MenuBar. Itens so de texto; "clicked" vira <paramref name="onAction"/>.</summary>
internal sealed class MenuHandler(TrayState state, Action<string> onAction) : IPathMethodHandler
{
    public string Path => Names.MenuPath;
    public bool HandlesChildPaths => false;

    public ValueTask HandleMethodAsync(MethodContext ctx)
    {
        var req = ctx.Request;
        string iface = req.InterfaceAsString ?? "", member = req.MemberAsString ?? "";
        switch (iface, member)
        {
            case ("org.freedesktop.DBus.Introspectable", "Introspect"):
                ctx.ReplyIntrospectXml(new[] { IntrospectionXml.DBusIntrospectable, IntrospectionXml.DBusProperties, Names.MenuXml }, Array.Empty<string>());
                break;
            case (Names.PropsIface, "Get"):
            {
                var r = req.GetBodyReader(); r.ReadString(); string name = r.ReadString();
                var w = ctx.CreateReplyWriter("v");
                switch (name)
                {
                    case "Version": w.WriteVariantUInt32(3); break;
                    case "TextDirection": w.WriteVariantString("ltr"); break;
                    case "Status": w.WriteVariantString("normal"); break;
                    case "IconThemePath": Wire.VariantHeader(ref w, "as"); w.WriteArray(Array.Empty<string>()); break;
                    default: ctx.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "no such property"); return default;
                }
                ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.PropsIface, "GetAll"):
            {
                var w = ctx.CreateReplyWriter("a{sv}");
                var d = w.WriteDictionaryStart();
                Wire.Entry(ref w, "Version"); w.WriteVariantUInt32(3);
                Wire.Entry(ref w, "TextDirection"); w.WriteVariantString("ltr");
                Wire.Entry(ref w, "Status"); w.WriteVariantString("normal");
                Wire.Entry(ref w, "IconThemePath"); Wire.VariantHeader(ref w, "as"); w.WriteArray(Array.Empty<string>());
                w.WriteDictionaryEnd(d);
                ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.MenuIface, "GetLayout"):
            {
                var r = req.GetBodyReader(); int parent = r.ReadInt32();
                var w = ctx.CreateReplyWriter("u(ia{sv}av)");
                w.WriteUInt32(state.MenuRevision);
                if (parent == 0) Wire.MenuLayout(ref w, 0, null, state.Menu);
                else { var e = state.Find(parent); Wire.MenuLayout(ref w, parent, e, null); }
                ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.MenuIface, "GetGroupProperties"):
            {
                var r = req.GetBodyReader(); int[] ids = r.ReadArrayOfInt32();
                var w = ctx.CreateReplyWriter("a(ia{sv})");
                var a = w.WriteArrayStart(DBusType.Struct);
                foreach (var id in ids.Length == 0 ? state.Menu.Select(m => m.Id).Prepend(0).ToArray() : ids)
                {
                    w.WriteStructureStart(); w.WriteInt32(id); Wire.MenuProps(ref w, state.Find(id), root: id == 0);
                }
                w.WriteArrayEnd(a);
                ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.MenuIface, "GetProperty"):
            {
                var r = req.GetBodyReader(); int id = r.ReadInt32(); string name = r.ReadString();
                var e = state.Find(id);
                var w = ctx.CreateReplyWriter("v");
                if (name == "label" && e is not null) w.WriteVariantString(e.Label); else w.WriteVariantString("");
                ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.MenuIface, "Event"):
            {
                var r = req.GetBodyReader(); int id = r.ReadInt32(); string ev = r.ReadString();
                if (ev == "clicked" && state.Find(id) is { ActionKey: { } key }) onAction(key);
                Names.ReplyEmpty(ctx);
                break;
            }
            case (Names.MenuIface, "EventGroup"):
            {
                var r = req.GetBodyReader();
                var end = r.ReadArrayStart(DBusType.Struct);
                while (r.HasNext(end))
                {
                    r.AlignStruct(); int id = r.ReadInt32(); string ev = r.ReadString(); r.ReadVariantValue(); r.ReadUInt32();
                    if (ev == "clicked" && state.Find(id) is { ActionKey: { } key }) onAction(key);
                }
                var w = ctx.CreateReplyWriter("ai");
                var a = w.WriteArrayStart(DBusType.Int32); w.WriteArrayEnd(a);
                ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.MenuIface, "AboutToShow"):
            {
                var w = ctx.CreateReplyWriter("b"); w.WriteBool(false); ctx.Reply(w.CreateMessage());
                break;
            }
            case (Names.MenuIface, "AboutToShowGroup"):
            {
                var w = ctx.CreateReplyWriter("aiai");
                var a = w.WriteArrayStart(DBusType.Int32); w.WriteArrayEnd(a);
                var b = w.WriteArrayStart(DBusType.Int32); w.WriteArrayEnd(b);
                ctx.Reply(w.CreateMessage());
                break;
            }
            default:
                ctx.ReplyUnknownMethodError();
                break;
        }
        return default;
    }
}
