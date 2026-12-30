using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Maimai.VoiceInputIme;

/// <summary>Excelは選択が1セルで空と確認できるときだけ編集を始める。COMによるセル値の変更はしない。</summary>
internal static class ExcelGrid
{
    internal static EditorTarget? Capture(Focus f, nint ime)
    {
        var iid = new Guid("00020400-0000-0000-C000-000000000046");
        if (AccessibleObjectFromWindow(f.Edit, 0xfffffff0, iid, out var doc) != 0 || doc == null) return null;
        var objects = new Stack<object>();
        dynamic Keep(object o) { objects.Push(o); return o; }
        try
        {
            dynamic window = Keep(doc);
            if ((long)window.Hwnd != f.Window) return null;
            dynamic selection = Keep(window.Selection);
            dynamic active = Keep(window.ActiveCell);
            dynamic sheets = Keep(window.SelectedSheets);
            if (sheets.Count != 1 || selection.CountLarge != 1 || selection.MergeCells is not false ||
                selection.HasFormula is not false || selection.Value2 is not null) return null;
            int row = selection.Row, col = selection.Column;
            if (row != active.Row || col != active.Column) return null;
            dynamic sheet = Keep(selection.Parent);
            dynamic book = Keep(sheet.Parent);
            if (sheet.ProtectContents is not false || book.ReadOnly is not false) return null;
            // 同じEXCEL7でシートを切り替えても取り違えない。ファイル名やセル内容をログに出さない。
            string id = $"{book.FullName}\0{sheet.Name}";
            var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
            return new(f, ime, 0, 0, col, row, null, null) { Sheet = identity };
        }
        finally
        {
            while (objects.TryPop(out var o)) if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
    }

    [DllImport("oleacc")] private static extern int AccessibleObjectFromWindow(nint hwnd, uint objectId,
        in Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object o);
}
