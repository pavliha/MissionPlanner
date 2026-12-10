using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner;
using Newtonsoft.Json;
using SkiaSharp;
using Application = System.Windows.Forms.Application;
using Rectangle = System.Drawing.Rectangle;

namespace Xamarin.GCSViews
{
    public partial class WinForms
    {
        const string DebugApiPortVariable = "MP_DEBUG_API";
        const string DebugApiHeader = "X-MP-Debug";

        class DebugNode
        {
            public string name;
            public string type;
            public string text;
            public int x;
            public int y;
            public int width;
            public int height;
            public bool visible;
            public bool enabled;
            public DebugNode[] children;
            [JsonIgnore] public Control control;
        }

        class DebugReply
        {
            public int status = 200;
            public string type = "application/json";
            public byte[] body = new byte[0];
        }

        static void StartDebugApi()
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable(DebugApiPortVariable), out var port))
                return;

            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            Console.WriteLine("Debug API on http://127.0.0.1:" + port + "/");

            Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    var reply = await DebugReplyFor(context.Request).ConfigureAwait(false);
                    context.Response.StatusCode = reply.status;
                    context.Response.ContentType = reply.type;
                    try
                    {
                        context.Response.Close(reply.body, true);
                    }
                    catch (HttpListenerException)
                    {
                        context.Response.Abort();
                    }
                }
            });
        }

        static async Task<DebugReply> DebugReplyFor(HttpListenerRequest request)
        {
            if (request.Headers[DebugApiHeader] == null)
                return DebugJson(403, new {error = "send the " + DebugApiHeader + " header"});

            try
            {
                return await DebugRoute(request.HttpMethod + " " + request.Url.AbsolutePath, request.QueryString)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return DebugJson(500, new {error = ex.ToString()});
            }
        }

        static async Task<DebugReply> DebugRoute(string route, NameValueCollection query)
        {
            if (route == "GET /screenshot")
                return new DebugReply {type = "image/png", body = await DebugScreenshot().ConfigureAwait(false)};

            if (route == "GET /tree")
                return DebugJson(200, OnFormsThread(() => DebugRoots(query["all"] == "1")));

            if (route == "POST /click")
                return DebugClick(query);

            if (route == "POST /scroll")
            {
                Scroll(double.Parse(query["x"]), double.Parse(query["y"]), double.Parse(query["points"]));
                return DebugJson(200, new {scrolled = query["points"]});
            }

            if (route == "POST /text")
                return DebugSetText(query);

            return DebugJson(404, new
            {
                routes = new[]
                {
                    "GET /screenshot", "GET /tree[?all=1]", "POST /click?x=&y=", "POST /click?name=[&text=]",
                    "POST /text?name=&value=", "POST /scroll?x=&y=&points="
                }
            });
        }

        static DebugReply DebugJson(int status, object value)
        {
            return new DebugReply
            {
                status = status,
                body = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, Formatting.Indented))
            };
        }

        static T OnFormsThread<T>(Func<T> read)
        {
            return (T) MainV2.instance.Invoke(read);
        }

        static Task<byte[]> DebugScreenshot()
        {
            return OnMainThread(() =>
            {
                var info = new SKImageInfo(Screen.PrimaryScreen.Bounds.Width, Screen.PrimaryScreen.Bounds.Height);
                using (var surface = SKSurface.Create(info))
                {
                    surface.Canvas.Clear(SKColors.Gray);
                    DrawForms(surface.Canvas);
                    using (var image = surface.Snapshot())
                    using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
                        return png.ToArray();
                }
            });
        }

        static DebugReply DebugClick(NameValueCollection query)
        {
            if (query["name"] == null && query["text"] == null)
                return DebugClickAt(int.Parse(query["x"]), int.Parse(query["y"]));

            var node = OnFormsThread(() => DebugFind(query["name"], query["text"]));
            return node == null
                ? DebugJson(404, new {error = "no visible control matches"})
                : DebugClickAt(node.x + node.width / 2, node.y + node.height / 2);
        }

        static DebugReply DebugClickAt(int x, int y)
        {
            var at = (IntPtr) (y << 16 | x);
            var left = new IntPtr((int) MsgButtons.MK_LBUTTON);
            XplatUI.driver.SendMessage(IntPtr.Zero, Msg.WM_MOUSEMOVE, IntPtr.Zero, at);
            XplatUI.driver.SendMessage(IntPtr.Zero, Msg.WM_LBUTTONDOWN, left, at);
            XplatUI.driver.SendMessage(IntPtr.Zero, Msg.WM_LBUTTONUP, left, at);
            XplatUIMine.PaintPending = true;
            return DebugJson(200, new {clicked = new {x, y}});
        }

        static DebugReply DebugSetText(NameValueCollection query)
        {
            var found = OnFormsThread(() =>
            {
                var node = DebugFind(query["name"], null);
                if (node?.control == null)
                    return false;
                node.control.Text = query["value"];
                return true;
            });
            XplatUIMine.PaintPending = true;
            return found
                ? DebugJson(200, new {name = query["name"], text = query["value"]})
                : DebugJson(404, new {error = "no visible control with that name"});
        }

        static DebugNode DebugFind(string name, string text)
        {
            return DebugFlatten(DebugRoots(false).Reverse())
                .FirstOrDefault(node => (name == null || node.name == name) && (text == null || node.text == text));
        }

        static IEnumerable<DebugNode> DebugFlatten(IEnumerable<DebugNode> nodes)
        {
            return nodes.SelectMany(node => new[] {node}.Concat(DebugFlatten(node.children)));
        }

        static DebugNode[] DebugRoots(bool all)
        {
            return TopLevelControls().Select(control => DebugControl(control, all)).ToArray();
        }

        static Control[] TopLevelControls()
        {
            lock (Hwnd.windows)
                return Application.OpenForms.Cast<Control>()
                    .Concat(Hwnd.windows.Values.OfType<Hwnd>()
                        .Where(hwnd => hwnd.topmost && hwnd.Mapped && hwnd.Visible)
                        .Select(hwnd => Control.FromHandle(hwnd.ClientWindow))
                        .Where(control => control != null))
                    .Distinct()
                    .ToArray();
        }

        static DebugNode DebugControl(Control control, bool all)
        {
            var bounds = control.RectangleToScreen(control.ClientRectangle);
            var strip = control as ToolStrip;
            var items = strip == null
                ? Enumerable.Empty<DebugNode>()
                : strip.Items.Cast<ToolStripItem>()
                    .Where(item => all || item.Visible)
                    .Select(item => DebugItem(strip, item));
            var children = control.Controls.Cast<Control>()
                .Where(child => all || child.Visible)
                .Select(child => DebugControl(child, all));

            return DebugNodeOf(control.Name, control.GetType().Name, control.Text, bounds, control.Visible,
                control.Enabled, items.Concat(children).ToArray(), control);
        }

        static DebugNode DebugItem(ToolStrip strip, ToolStripItem item)
        {
            return DebugNodeOf(item.Name, item.GetType().Name, item.Text, strip.RectangleToScreen(item.Bounds),
                item.Visible, item.Enabled, new DebugNode[0], null);
        }

        static DebugNode DebugNodeOf(string name, string type, string text, Rectangle bounds, bool visible,
            bool enabled, DebugNode[] children, Control control)
        {
            return new DebugNode
            {
                name = name, type = type, text = text, x = bounds.X, y = bounds.Y, width = bounds.Width,
                height = bounds.Height, visible = visible, enabled = enabled, children = children, control = control
            };
        }
    }
}
