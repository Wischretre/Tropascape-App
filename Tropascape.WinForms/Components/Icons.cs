using System.Drawing;
using System.Drawing.Drawing2D;

namespace Tropascape.WinForms.Components;

/// <summary>
/// Line icons drawn with GDI+ (no image files). Each method fits its icon inside the rectangle it is given.
/// </summary>
public static class Icons
{
    public static void Dashboard(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cell = r.Width * 0.36f;
        float gap = r.Width * 0.12f;
        float x0 = r.X + (r.Width - (cell * 2 + gap)) / 2f;
        float y0 = r.Y + (r.Height - (cell * 2 + gap)) / 2f;

        for (int row = 0; row < 2; row++)
        {
            for (int col = 0; col < 2; col++)
            {
                g.DrawRectangle(pen, x0 + col * (cell + gap), y0 + row * (cell + gap), cell, cell);
            }
        }
    }

    /// <summary>Box with a lid and tape: the Total Products KPI (web icon: package).</summary>
    public static void Package(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x0 = r.X + r.Width * 0.1f;
        float x1 = r.X + r.Width * 0.9f;
        float top = r.Y + r.Height * 0.1f;
        float lid = r.Y + r.Height * 0.32f;
        float bottom = r.Y + r.Height * 0.9f;
        float cx = r.X + r.Width / 2f;

        g.DrawRectangle(pen, x0, lid, x1 - x0, bottom - lid);
        g.DrawLines(pen, new[] { new PointF(x0, lid), new PointF(cx, top), new PointF(x1, lid) });
        g.DrawLine(pen, cx, top, cx, bottom);
    }

    /// <summary>Three stacked layers: the Available Stocks KPI (web icon: stack).</summary>
    public static void Stack(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x0 = r.X + r.Width * 0.12f;
        float x1 = r.X + r.Width * 0.88f;
        float layer = r.Height * 0.2f;

        for (int i = 0; i < 3; i++)
        {
            float y = r.Y + r.Height * (0.14f + i * 0.27f);
            g.DrawRectangle(pen, x0, y, x1 - x0, layer);
        }
    }

    /// <summary>Envelope: the email field icon (web MAIL path).</summary>
    public static void Mail(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x0 = r.X + r.Width * 0.12f;
        float x1 = r.X + r.Width * 0.88f;
        float y0 = r.Y + r.Height * 0.22f;
        float y1 = r.Y + r.Height * 0.78f;
        g.DrawRectangle(pen, x0, y0, x1 - x0, y1 - y0);
        g.DrawLines(pen, new[]
        {
            new PointF(x0, y0), new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.54f), new PointF(x1, y0),
        });
    }

    /// <summary>Open eye: the show password icon (web EYE path).</summary>
    public static void Eye(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        DrawEyeOutline(g, pen, r);
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        float rad = r.Width * 0.14f;
        g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2, rad * 2);
    }

    /// <summary>Eye with a slash: the hide password icon (web EYE_OFF path).</summary>
    public static void EyeOff(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        DrawEyeOutline(g, pen, r);
        g.DrawLine(pen, r.X + r.Width * 0.12f, r.Y + r.Height * 0.12f, r.X + r.Width * 0.88f, r.Y + r.Height * 0.88f);
    }

    /// <summary>Shield with a check: the security note icon (web SHIELD path).</summary>
    public static void Shield(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawPolygon(pen, new[]
        {
            new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.06f),
            new PointF(r.X + r.Width * 0.9f, r.Y + r.Height * 0.2f),
            new PointF(r.X + r.Width * 0.9f, r.Y + r.Height * 0.5f),
            new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.94f),
            new PointF(r.X + r.Width * 0.1f, r.Y + r.Height * 0.5f),
            new PointF(r.X + r.Width * 0.1f, r.Y + r.Height * 0.2f),
        });
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.34f, r.Y + r.Height * 0.5f),
            new PointF(r.X + r.Width * 0.46f, r.Y + r.Height * 0.62f),
            new PointF(r.X + r.Width * 0.68f, r.Y + r.Height * 0.38f),
        });
    }

    private static void DrawEyeOutline(Graphics g, Pen pen, Rectangle r)
    {
        float left = r.X + r.Width * 0.08f;
        float right = r.X + r.Width * 0.92f;
        float cy = r.Y + r.Height * 0.5f;
        float top = r.Y + r.Height * 0.2f;
        float bottom = r.Y + r.Height * 0.8f;
        g.DrawBezier(pen, left, cy, left + r.Width * 0.22f, top, right - r.Width * 0.22f, top, right, cy);
        g.DrawBezier(pen, left, cy, left + r.Width * 0.22f, bottom, right - r.Width * 0.22f, bottom, right, cy);
    }

    public static void Requisition(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x = r.X + r.Width * 0.15f;
        float y = r.Y + r.Height * 0.16f;
        float w = r.Width * 0.7f;
        float h = r.Height * 0.8f;

        g.DrawRectangle(pen, x, y, w, h);

        float clipW = w * 0.4f;
        float clipH = h * 0.16f;
        g.DrawRectangle(pen, x + (w - clipW) / 2f, y - clipH / 2f, clipW, clipH);

        for (int i = 0; i < 3; i++)
        {
            float ly = y + h * (0.42f + i * 0.18f);
            g.DrawLine(pen, x + w * 0.22f, ly, x + w * 0.78f, ly);
        }
    }

    public static void Inventory(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cx = r.X + r.Width / 2f;
        float x0 = r.X + r.Width * 0.12f;
        float x1 = r.X + r.Width * 0.88f;
        float y0 = r.Y + r.Height * 0.08f;
        float ya = r.Y + r.Height * 0.28f;
        float yb = r.Y + r.Height * 0.72f;
        float y1 = r.Y + r.Height * 0.92f;
        float ym = r.Y + r.Height * 0.5f;

        g.DrawPolygon(pen, new[]
        {
            new PointF(cx, y0), new PointF(x1, ya), new PointF(x1, yb),
            new PointF(cx, y1), new PointF(x0, yb), new PointF(x0, ya),
        });
        g.DrawLine(pen, x0, ya, cx, ym);
        g.DrawLine(pen, x1, ya, cx, ym);
        g.DrawLine(pen, cx, ym, cx, y1);
    }

    public static void Purchasing(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x = r.X + r.Width * 0.14f;
        float y = r.Y + r.Height * 0.34f;
        float w = r.Width * 0.72f;
        float h = r.Height * 0.6f;

        g.DrawRectangle(pen, x, y, w, h);

        float handleW = w * 0.42f;
        g.DrawArc(pen, x + (w - handleW) / 2f, r.Y + r.Height * 0.1f, handleW, r.Height * 0.4f, 180, 180);
    }

    public static void Delivery(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float w = r.Width;
        float h = r.Height;
        float x = r.X;
        float y = r.Y;

        // Cargo box
        g.DrawRectangle(pen, x + w * 0.04f, y + h * 0.26f, w * 0.58f, h * 0.44f);

        // Cab with its back wall
        g.DrawLines(pen, new[]
        {
            new PointF(x + w * 0.62f, y + h * 0.38f),
            new PointF(x + w * 0.8f, y + h * 0.38f),
            new PointF(x + w * 0.96f, y + h * 0.56f),
            new PointF(x + w * 0.96f, y + h * 0.7f),
            new PointF(x + w * 0.62f, y + h * 0.7f),
        });
        g.DrawLine(pen, x + w * 0.62f, y + h * 0.38f, x + w * 0.62f, y + h * 0.7f);

        // Wheels
        float rw = w * 0.1f;
        float wy = y + h * 0.76f;
        g.DrawEllipse(pen, x + w * 0.22f - rw, wy - rw, rw * 2, rw * 2);
        g.DrawEllipse(pen, x + w * 0.78f - rw, wy - rw, rw * 2, rw * 2);
    }

    public static void Sun(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        float core = r.Width * 0.2f;

        g.DrawEllipse(pen, cx - core, cy - core, core * 2, core * 2);
        DrawRays(g, pen, cx, cy, r.Width * 0.34f, r.Width * 0.46f);
    }

    public static void Settings(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        float ring = r.Width * 0.3f;
        float hole = r.Width * 0.12f;

        g.DrawEllipse(pen, cx - ring, cy - ring, ring * 2, ring * 2);
        g.DrawEllipse(pen, cx - hole, cy - hole, hole * 2, hole * 2);
        DrawRays(g, pen, cx, cy, ring, r.Width * 0.46f);
    }

    public static void LogOut(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x0 = r.X + r.Width * 0.1f;
        float x1 = r.X + r.Width * 0.9f;
        float y0 = r.Y + r.Height * 0.12f;
        float y1 = r.Y + r.Height * 0.88f;
        float door = x0 + r.Width * 0.42f;
        float cy = r.Y + r.Height / 2f;

        g.DrawLines(pen, new[]
        {
            new PointF(door, y0), new PointF(x0, y0), new PointF(x0, y1), new PointF(door, y1),
        });
        g.DrawLine(pen, x0 + r.Width * 0.3f, cy, x1, cy);
        g.DrawLines(pen, new[]
        {
            new PointF(x1 - r.Width * 0.2f, cy - r.Height * 0.2f),
            new PointF(x1, cy),
            new PointF(x1 - r.Width * 0.2f, cy + r.Height * 0.2f),
        });
    }

    public static void Warning(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cx = r.X + r.Width / 2f;
        float top = r.Y + r.Height * 0.12f;
        float bottom = r.Y + r.Height * 0.88f;
        float left = r.X + r.Width * 0.08f;
        float right = r.X + r.Width * 0.92f;

        g.DrawPolygon(pen, new[] { new PointF(cx, top), new PointF(right, bottom), new PointF(left, bottom) });
        g.DrawLine(pen, cx, r.Y + r.Height * 0.4f, cx, r.Y + r.Height * 0.64f);

        float dot = r.Width * 0.06f;
        using SolidBrush brush = new(c);
        g.FillEllipse(brush, cx - dot, r.Y + r.Height * 0.72f, dot * 2, dot * 2);
    }

    /// <summary>Circle with a diagonal slash: the Out of Stock badge (web ui.js ban icon).</summary>
    public static void Ban(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float inset = r.Width * 0.12f;
        g.DrawEllipse(pen, r.X + inset, r.Y + inset, r.Width - inset * 2, r.Height - inset * 2);
        g.DrawLine(pen, r.X + r.Width * 0.24f, r.Y + r.Height * 0.76f, r.X + r.Width * 0.76f, r.Y + r.Height * 0.24f);
    }

    /// <summary>Tray with a down arrow: the Export button.</summary>
    public static void Export(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cx = r.X + r.Width / 2f;
        float top = r.Y + r.Height * 0.12f;
        float bottom = r.Y + r.Height * 0.62f;
        g.DrawLine(pen, cx, top, cx, bottom);
        g.DrawLines(pen, new[]
        {
            new PointF(cx - r.Width * 0.22f, bottom - r.Height * 0.2f),
            new PointF(cx, bottom),
            new PointF(cx + r.Width * 0.22f, bottom - r.Height * 0.2f),
        });
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.12f, r.Y + r.Height * 0.66f),
            new PointF(r.X + r.Width * 0.12f, r.Y + r.Height * 0.88f),
            new PointF(r.X + r.Width * 0.88f, r.Y + r.Height * 0.88f),
            new PointF(r.X + r.Width * 0.88f, r.Y + r.Height * 0.66f),
        });
    }

    /// <summary>Downward chevron: the category field's drop-down button.</summary>
    public static void Chevron(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float cy = r.Y + r.Height * 0.4f;
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.2f, cy),
            new PointF(r.X + r.Width * 0.5f, cy + r.Height * 0.3f),
            new PointF(r.X + r.Width * 0.8f, cy),
        });
    }

    /// <summary>Clipboard: the Stock Count header button (web icon: clipboard, viewBox 24).</summary>
    public static void Clipboard(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawRectangle(pen, GX(r, 5), GY(r, 4), GX(r, 19) - GX(r, 5), GY(r, 21) - GY(r, 4));
        g.DrawRectangle(pen, GX(r, 9), GY(r, 4), GX(r, 15) - GX(r, 9), GY(r, 7) - GY(r, 4));
        g.DrawLine(pen, GX(r, 9), GY(r, 12), GX(r, 15), GY(r, 12));
        g.DrawLine(pen, GX(r, 9), GY(r, 16), GX(r, 13), GY(r, 16));
    }

    /// <summary>Box: the Restock Form header button (web icon: box, viewBox 24).</summary>
    public static void Box(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawPolygon(pen, new[]
        {
            new PointF(GX(r, 21), GY(r, 8)), new PointF(GX(r, 12), GY(r, 3)), new PointF(GX(r, 3), GY(r, 8)),
            new PointF(GX(r, 3), GY(r, 16)), new PointF(GX(r, 12), GY(r, 21)), new PointF(GX(r, 21), GY(r, 16)),
        });
        g.DrawLines(pen, new[] { new PointF(GX(r, 3), GY(r, 8)), new PointF(GX(r, 12), GY(r, 13)), new PointF(GX(r, 21), GY(r, 8)) });
        g.DrawLine(pen, GX(r, 12), GY(r, 13), GX(r, 12), GY(r, 21));
    }

    /// <summary>Check mark: the Adjustment Approvals header button (web icon: check, viewBox 24).</summary>
    public static void Check(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawLines(pen, new[] { new PointF(GX(r, 5), GY(r, 12)), new PointF(GX(r, 10), GY(r, 17)), new PointF(GX(r, 20), GY(r, 7)) });
    }

    /// <summary>Plus: the Add Item header button (web icon: plus, viewBox 24).</summary>
    public static void Plus(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawLine(pen, GX(r, 12), GY(r, 5), GX(r, 12), GY(r, 19));
        g.DrawLine(pen, GX(r, 5), GY(r, 12), GX(r, 19), GY(r, 12));
    }

    /// <summary>Triangle with an exclamation mark: the Low Stock KPI (web icon: alert, viewBox 24).</summary>
    public static void Alert(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawPolygon(pen, new[] { new PointF(GX(r, 12), GY(r, 3)), new PointF(GX(r, 22), GY(r, 21)), new PointF(GX(r, 2), GY(r, 21)) });
        g.DrawLine(pen, GX(r, 12), GY(r, 10), GX(r, 12), GY(r, 15));
        float dot = r.Width * 0.06f;
        using SolidBrush brush = new(c);
        g.FillEllipse(brush, GX(r, 12) - dot, GY(r, 18) - dot, dot * 2, dot * 2);
    }

    /// <summary>Folder: the Open Requests KPI (web icon: folder, viewBox 24).</summary>
    public static void Folder(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawPolygon(pen, new[]
        {
            new PointF(GX(r, 3), GY(r, 5)), new PointF(GX(r, 9), GY(r, 5)), new PointF(GX(r, 11), GY(r, 7)),
            new PointF(GX(r, 21), GY(r, 7)), new PointF(GX(r, 21), GY(r, 19)), new PointF(GX(r, 3), GY(r, 19)),
        });
    }

    /// <summary>Clock: the Pending Approval KPI (web icon: clock, viewBox 24).</summary>
    public static void Clock(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        g.DrawEllipse(pen, GX(r, 3), GY(r, 3), GX(r, 21) - GX(r, 3), GY(r, 21) - GY(r, 3));
        g.DrawLines(pen, new[] { new PointF(GX(r, 12), GY(r, 7)), new PointF(GX(r, 12), GY(r, 12)), new PointF(GX(r, 15), GY(r, 15)) });
    }

    /// <summary>Circle with the right half filled: the Partially Fulfilled KPI (web icon: halfCircle, viewBox 24).</summary>
    public static void HalfCircle(Graphics g, Rectangle r, Color c)
    {
        Begin(g);
        using Pen pen = MakePen(c, r);
        float x = GX(r, 3);
        float y = GY(r, 3);
        float w = GX(r, 21) - GX(r, 3);
        float h = GY(r, 21) - GY(r, 3);
        g.DrawEllipse(pen, x, y, w, h);
        using SolidBrush brush = new(c);
        g.FillPie(brush, x, y, w, h, -90, 180);
    }

    /// <summary>Maps an x coordinate on the web's 24-unit icon grid into the rectangle.</summary>
    private static float GX(Rectangle r, float x) => r.X + r.Width * x / 24f;

    /// <summary>Maps a y coordinate on the web's 24-unit icon grid into the rectangle.</summary>
    private static float GY(Rectangle r, float y) => r.Y + r.Height * y / 24f;

    private static void DrawRays(Graphics g, Pen pen, float cx, float cy, float inner, float outer)
    {
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4;
            float dx = (float)Math.Cos(angle);
            float dy = (float)Math.Sin(angle);
            g.DrawLine(pen, cx + dx * inner, cy + dy * inner, cx + dx * outer, cy + dy * outer);
        }
    }

    private static void Begin(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
    }

    private static Pen MakePen(Color c, Rectangle r)
    {
        float width = Math.Max(1.5f, r.Width / 13f);
        return new Pen(c, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
    }
}
