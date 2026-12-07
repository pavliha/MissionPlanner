using System;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace Xamarin.GCSViews
{
    public partial class WinForms
    {
        const int DialogTitleHeight = 26;
        static readonly SKPaint DialogScrim = new SKPaint {Color = new SKColor(0, 0, 0, 120)};
        static readonly SKPaint DialogTitleFill = new SKPaint {Color = new SKColor(58, 58, 58)};
        static readonly SKPaint DialogBorder = new SKPaint
            {Color = new SKColor(120, 120, 120), Style = SKPaintStyle.Stroke, StrokeWidth = 1};
        static readonly SKPaint DialogTitleText = new SKPaint
            {Color = SKColors.White, TextSize = 13, IsAntialias = true};

        static void DrawDialogFrame(SKCanvas canvas, Form form)
        {
            var bounds = form.Bounds;
            var frame = SKRect.Create(bounds.X - 1, bounds.Y - DialogTitleHeight, bounds.Width + 2,
                bounds.Height + DialogTitleHeight + 1);

            if (form.Modal)
                canvas.DrawRect(SKRect.Create(0, 0, Screen.PrimaryScreen.Bounds.Width,
                    Screen.PrimaryScreen.Bounds.Height), DialogScrim);

            canvas.DrawRect(frame, DialogTitleFill);
            canvas.DrawText(form.Text ?? "", frame.Left + 10, bounds.Y - 8, DialogTitleText);
            canvas.DrawRect(frame, DialogBorder);
        }

        static void DrawForm(SKCanvas canvas, Form form)
        {
            if (form is MainV2 && form.WindowState != FormWindowState.Maximized)
                form.BeginInvokeIfRequired(() => { form.WindowState = FormWindowState.Maximized; });

            try
            {
                if (!(form is MainV2) && form.Visible && !form.TopMost &&
                    form.FormBorderStyle != FormBorderStyle.None)
                    DrawDialogFrame(canvas, form);

                FormsRender.DrawOntoCanvas(form.Handle, canvas, true);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        static void DrawTopmost(SKCanvas canvas, Hwnd hw)
        {
            var control = Control.FromHandle(hw.ClientWindow);
            if (control == null)
                return;
            if (control is Form dialog && dialog.FormBorderStyle != FormBorderStyle.None)
                DrawDialogFrame(canvas, dialog);
            FormsRender.DrawOntoCanvas(hw.ClientWindow, canvas, true);
        }

        static void DrawForms(SKCanvas canvas)
        {
            Application.OpenForms.Cast<Form>().ToArray()
                .Where(form => form.IsHandleCreated)
                .ToList()
                .ForEach(form => DrawForm(canvas, form));

            Hwnd[] menus;
            lock (Hwnd.windows)
                menus = Hwnd.windows.Values.OfType<Hwnd>()
                    .Where(hw => hw.topmost && hw.Mapped && hw.Visible).ToArray();
            menus.ToList().ForEach(hw => DrawTopmost(canvas, hw));
        }
    }
}
