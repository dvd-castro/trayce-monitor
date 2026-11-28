using Tmds.DBus.Protocol;
using Trayce.Core;

namespace Trayce.Linux.Tray;

/// <summary>Imagem do indicador: ARGB32 em ordem de rede (A, R, G, B por pixel), como o StatusNotifierItem pede.</summary>
internal sealed record Pixmap(int Width, int Height, byte[] Argb)
{
    public static Pixmap FromRing(int size, int level, TrayceMonitor.Core.Band band, TrayceMonitor.Core.RingPalette pal)
    {
        uint[] px = TrayceMonitor.RingIcon.Render(size, level, band, pal);
        var b = new byte[px.Length * 4];
        for (int i = 0; i < px.Length; i++) { uint p = px[i]; b[i * 4] = (byte)(p >> 24); b[i * 4 + 1] = (byte)(p >> 16); b[i * 4 + 2] = (byte)(p >> 8); b[i * 4 + 3] = (byte)p; }
        return new Pixmap(size, size, b);
    }
}

/// <summary>Escrita dos tipos compostos do StatusNotifierItem e do DBusMenu sobre o MessageWriter.</summary>
internal static class Wire
{
    public static void Pixmaps(ref MessageWriter w, IReadOnlyList<Pixmap> list)
    {
        var a = w.WriteArrayStart(DBusType.Struct);
        foreach (var p in list) { w.WriteStructureStart(); w.WriteInt32(p.Width); w.WriteInt32(p.Height); w.WriteArray(p.Argb); }
        w.WriteArrayEnd(a);
    }

    /// <summary>Variante cujo tipo e dado pela assinatura: o cabecalho de uma variante e a propria assinatura.</summary>
    public static void VariantHeader(ref MessageWriter w, string signature) => w.WriteSignature(signature);

    public static void Entry(ref MessageWriter w, string key) { w.WriteDictionaryEntryStart(); w.WriteString(key); }

    /// <summary>Propriedades de um item do menu (a{sv}).</summary>
    public static void MenuProps(ref MessageWriter w, MenuEntry? e, bool root)
    {
        var d = w.WriteDictionaryStart();
        if (root) { Entry(ref w, "children-display"); w.WriteVariantString("submenu"); }
        else if (e is not null)
        {
            if (e.Kind == MenuKind.Separator) { Entry(ref w, "type"); w.WriteVariantString("separator"); }
            else
            {
                Entry(ref w, "label"); w.WriteVariantString(e.Label);
                Entry(ref w, "enabled"); w.WriteVariantBool(e.Enabled);
                Entry(ref w, "visible"); w.WriteVariantBool(true);
                if (e.Kind == MenuKind.Toggle)
                {
                    Entry(ref w, "toggle-type"); w.WriteVariantString("checkmark");
                    Entry(ref w, "toggle-state"); w.WriteVariantInt32(e.Checked ? 1 : 0);
                }
            }
        }
        w.WriteDictionaryEnd(d);
    }

    /// <summary>(ia{sv}av): o item e, se pedido, os filhos, cada um como variante de (ia{sv}av).</summary>
    public static void MenuLayout(ref MessageWriter w, int id, MenuEntry? e, IReadOnlyList<MenuEntry>? children)
    {
        w.WriteStructureStart();
        w.WriteInt32(id);
        MenuProps(ref w, e, root: id == 0);
        var a = w.WriteArrayStart(DBusType.Variant);
        if (children is not null)
            foreach (var c in children) { VariantHeader(ref w, "(ia{sv}av)"); MenuLayout(ref w, c.Id, c, null); }
        w.WriteArrayEnd(a);
    }
}
