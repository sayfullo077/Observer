using System.Drawing;
using System.Windows.Forms;

namespace Observer.Teacher
{
    static class Dialogs
    {
        public static string Prompt(string title, string label, string def, bool multiline = false, string okText = "Yuborish")
        {
            using (var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(480, multiline ? 220 : 130), Font = new Font("Segoe UI", 10) })
            {
                var l = new Label { Text = label, Left = 12, Top = 10, Width = 450 };
                var tb = new TextBox { Text = def, Left = 12, Top = 36, Width = 456, Multiline = multiline, Height = multiline ? 120 : 26, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None };
                var ok = new Button { Text = okText, DialogResult = DialogResult.OK, Left = 280, Width = 90, Top = f.ClientSize.Height - 40 };
                var cancel = new Button { Text = "Bekor", DialogResult = DialogResult.Cancel, Left = 378, Width = 90, Top = f.ClientSize.Height - 40 };
                f.Controls.AddRange(new Control[] { l, tb, ok, cancel });
                if (!multiline) f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog() == DialogResult.OK ? tb.Text : null;
            }
        }

        public static bool BlockList()
        {
            using (var f = new Form { Text = "Taqiqlangan dasturlar", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(480, 540), Font = new Font("Segoe UI", 10) })
            {
                var cb = new CheckBox { Text = "Bloklash yoqilgan (ro'yxatdagi dasturlar avtomatik yopiladi)", Checked = Settings.BlockEnabled, Left = 12, Top = 10, Width = 460 };
                var pr = new CheckBox { Text = "Himoya rejimi: o'quvchida Task Manager, cmd, PowerShell, regedit va\nxizmatlar oynasi ochilmaydi (Observer'ni to'xtatishga urinishning oldini oladi)", Checked = Settings.Protect, Left = 12, Top = 438, Width = 460, Height = 44 };
                var l = new Label { Text = "Har qatorga bitta dastur nomi (.exe siz). Nomini o'zgartirib qo'yilgan bo'lsa ham taniladi. Ro'yxatga qo'shishning oson yo'li: kompyuter ustida o'ng tugma → \"Ishlayotgan dasturlar\".", Left = 12, Top = 36, Width = 460, Height = 56 };
                var tb = new TextBox { Text = Settings.BlockList.Replace("\n", "\r\n"), Left = 12, Top = 94, Width = 456, Height = 330, Multiline = true, ScrollBars = ScrollBars.Vertical };
                var ok = new Button { Text = "Saqlash", DialogResult = DialogResult.OK, Left = 280, Width = 90, Top = 496 };
                var cancel = new Button { Text = "Bekor", DialogResult = DialogResult.Cancel, Left = 378, Width = 90, Top = 496 };
                f.Controls.AddRange(new Control[] { cb, l, tb, pr, ok, cancel });
                f.CancelButton = cancel;
                if (f.ShowDialog() != DialogResult.OK) return false;
                Settings.BlockEnabled = cb.Checked;
                Settings.Protect = pr.Checked;
                Settings.BlockList = tb.Text.Replace("\r", "");
                return true;
            }
        }
    }
}
