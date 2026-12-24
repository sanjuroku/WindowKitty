using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace WindowKitty
{
    // Shared building blocks for all windows
    static class Ui
    {
        public static readonly Color LineColor = Color.FromArgb(205, 205, 205), LinkColor = Color.FromArgb(0, 92, 175), SelectionColor = Color.FromArgb(217, 234, 249);
        static Icon icon;

        public static Icon Icon { get { return icon ?? (icon = new Icon(Resource("icon.ico"), SystemInformation.SmallIconSize)); } }
        public static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        public static Font Font(float size = 9, FontStyle style = FontStyle.Regular) { return new Font(Strings.T("FontName"), size, style); }

        public static T Add<T>(Control parent, T control) where T : Control
        {
            parent.Controls.Add(control);
            return control;
        }

        public static Label Label(Control parent, string text)
        {
            return Add(parent, new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 7, 3, 3) });
        }

        public static Label Note(Control parent, string text, int width)
        {
            Label label = Label(parent, text);
            label.ForeColor = Color.DimGray;
            label.MaximumSize = new Size(width, 0);
            return label;
        }

        public static CheckBox CheckBox(Control parent, string text, bool value = false) { return Add(parent, new CheckBox { Text = text, Checked = value, AutoSize = true, UseMnemonic = false }); }

        public static Button Button(Control parent, string text, Action click = null)
        {
            Button button = Add(parent, new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 2, 8, 2), UseMnemonic = false });
            if (click != null) button.Click += (sender, e) => Log.Try(text, click);
            return button;
        }

        // Arranges its controls itself, so texts of any language fit
        public static FlowLayoutPanel Stack(Control parent, FlowDirection direction)
        {
            var stack = new FlowLayoutPanel { FlowDirection = direction, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            stack.SuspendLayout();   // until Complete, otherwise every added control arranges all of them again
            return Add(parent, stack);
        }
        public static FlowLayoutPanel Row(Control parent) { return Stack(parent, FlowDirection.LeftToRight); }
        public static FlowLayoutPanel Column(Control parent) { return Stack(parent, FlowDirection.TopDown); }

        public static Label Line(Control parent) { return Add(parent, new Label { AutoSize = false, Height = 1, BackColor = LineColor }); }

        // A bold title with a line, and a stack for the controls below it
        public static FlowLayoutPanel Group(Control parent, string text, int width)
        {
            var header = Add(parent, new TableLayoutPanel { ColumnCount = 2, Size = new Size(width, 28), Margin = new Padding(0, 6, 0, 0) });
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label title = Label(header, text);
            title.Font = Font(9, FontStyle.Bold);
            title.Anchor = AnchorStyles.Left;
            title.Margin = new Padding(3);
            Line(header).Anchor = AnchorStyles.Left | AnchorStyles.Right;
            return Column(parent);
        }

        public static LinkLabel Link(Control parent, string text, Action click)
        {
            LinkLabel link = Add(parent, new LinkLabel { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 10, 15, 3), LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = LinkColor });
            link.LinkClicked += (sender, e) => Log.Try(text, click);
            return link;
        }

        public static void Prepare(Form form, string text)
        {
            form.Text = text;
            form.Icon = Icon;
            form.Font = Font();
            form.StartPosition = FormStartPosition.CenterScreen;
            form.SuspendLayout();
        }

        // Call after all controls are added: scales the layout to the screen DPI.
        public static void Complete(Form form)
        {
            ResumeStacks(form);
            form.AutoScaleDimensions = new SizeF(96, 96);
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.ResumeLayout(false);
            form.PerformLayout();
        }

        static void ResumeStacks(Control control)
        {
            foreach (Control child in control.Controls)
            {
                ResumeStacks(child);
                if (child is FlowLayoutPanel) child.ResumeLayout(true);
            }
        }

        // A visible window does not resize its nested panels by itself.
        public static void UpdateLayout(Control control)
        {
            foreach (Control child in control.Controls) UpdateLayout(child);
            control.PerformLayout();
        }

        public static bool IsOpen(Form form) { return form != null && !form.IsDisposed; }

        public static void Show(Form form)
        {
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Show();
            form.Activate();
        }

        // Shows a hidden window whose layout is still right. Otherwise every control would arrange all of them again.
        public static void ShowAgain(Form form)
        {
            PauseLayout(form, true);
            form.Show();
            PauseLayout(form, false);
        }

        static void PauseLayout(Control control, bool pause)
        {
            foreach (Control child in control.Controls) PauseLayout(child, pause);
            if (pause) control.SuspendLayout(); else control.ResumeLayout(false);
        }

        // Replaced in the tests
        public static Action<string, Form, MessageBoxIcon> Message = (text, owner, symbol) => MessageBox.Show(owner, text, App.Name, MessageBoxButtons.OK, symbol);
        public static Func<string, bool> Confirm = text => MessageBox.Show(text, App.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        public static Action<string> Open = target => System.Diagnostics.Process.Start(target);
    }
}
