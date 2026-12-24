using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Qwen4Widget
{
    public class BubbleForm : Form
    {
        public event Action CloseRequested;
        public event Action SnoozeRequested;
        public event Action Finished;

        private string message;
        private bool ask;
        private bool closing;
        private RectangleF btnKeep;
        private RectangleF btnClose;
        private bool hoverClose;
        private bool hoverKeep;
        private System.Windows.Forms.Timer autoTimer;
        private System.Windows.Forms.Timer fadeTimer;
        private Bitmap mascot;
        private bool handled;

        public BubbleForm(bool askButtons, string msg, Bitmap mascotImage)
        {
            ask = askButtons;
            message = msg;
            mascot = mascotImage;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = ask ? new Size(356, 120) : new Size(360, 88);
            BackColor = Color.FromArgb(255, 250, 236);
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Region = new Region(DrawUtil.RoundRect(new RectangleF(0, 0, Width, Height), 16f));
            Opacity = 0;
            // 两个按钮左右对称分布
            btnKeep = new RectangleF(56, 82, 112, 28);
            btnClose = new RectangleF(188, 82, 112, 28);

            fadeTimer = new System.Windows.Forms.Timer();
            fadeTimer.Interval = 18;
            fadeTimer.Tick += delegate { if (Opacity < 0.97) Opacity = Math.Min(0.98, Opacity + 0.14); else fadeTimer.Stop(); };

            autoTimer = new System.Windows.Forms.Timer();
            autoTimer.Interval = ask ? 45000 : 5500;
            autoTimer.Tick += delegate { autoTimer.Stop(); if (!closing && !handled) { handled = true; Close(); } };

            if (ask)
            {
                MouseMove += OnMouseMove2;
                MouseLeave += delegate { hoverClose = false; hoverKeep = false; Cursor = Cursors.Default; Invalidate(); if (!closing && !autoTimer.Enabled) autoTimer.Start(); };
                MouseEnter += delegate { autoTimer.Stop(); };
                MouseClick += OnMouseClick2;
            }
            else
            {
                MouseClick += delegate { handled = true; Close(); };
            }
            Shown += delegate { fadeTimer.Start(); autoTimer.Start(); };
            FormClosed += delegate { autoTimer.Stop(); fadeTimer.Stop(); if (Finished != null) Finished(); };
        }

        private void OnMouseMove2(object sender, MouseEventArgs e)
        {
            bool hc = ask && !closing && btnClose.Contains(e.Location);
            bool hk = ask && !closing && btnKeep.Contains(e.Location);
            if (hc != hoverClose || hk != hoverKeep) { hoverClose = hc; hoverKeep = hk; Invalidate(); }
            Cursor = (hc || hk) ? Cursors.Hand : Cursors.Default;
        }

        private void OnMouseClick2(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (closing) { handled = true; Close(); return; }
            if (btnClose.Contains(e.Location)) { handled = true; closing = true; autoTimer.Stop(); if (CloseRequested != null) CloseRequested(); }
            else if (btnKeep.Contains(e.Location)) { handled = true; autoTimer.Stop(); if (SnoozeRequested != null) SnoozeRequested(); }
        }

        public void ShowResult(string msg)
        {
            closing = true;
            hoverClose = false;
            hoverKeep = false;
            Cursor = Cursors.Default;
            message = msg;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            RectangleF r = new RectangleF(1.5f, 1.5f, Width - 4f, Height - 4f);
            // 卡通偏移阴影
            using (GraphicsPath sp = DrawUtil.RoundRect(new RectangleF(r.X, r.Y + 3f, r.Width, r.Height), 16f))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(55, 10, 30, 34))) g.FillPath(sb, sp);
            using (GraphicsPath path = DrawUtil.RoundRect(r, 16f))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 250, 236))) g.FillPath(bg, path);
            using (GraphicsPath path = DrawUtil.RoundRect(r, 16f))
            using (Pen border = new Pen(Color.FromArgb(18, 62, 68), 2f)) g.DrawPath(border, path);
            if (mascot != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (ask) g.DrawImage(mascot, 14, 14, 44, 44);
                else g.DrawImage(mascot, 12, 20, 44, 44);
            }
            using (Font f = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(24, 48, 52)))
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Near;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                if (ask) g.DrawString(message, f, tb, new RectangleF(66, 14, Width - 66 - 14, 62), sf);
                else g.DrawString(message, f, tb, new RectangleF(64, 16, Width - 64 - 14, 62), sf);
            }
            if (ask && !closing)
            {
                DrawCartoonButton(g, btnKeep, "先留着", false, hoverKeep);
                DrawCartoonButton(g, btnClose, "关闭模型", true, hoverClose);
            }
        }

        private void DrawCartoonButton(Graphics g, RectangleF rc, string text, bool primary, bool hover)
        {
            Color ink = Color.FromArgb(18, 62, 68);
            using (GraphicsPath sp = DrawUtil.RoundRect(new RectangleF(rc.X, rc.Y + 2.5f, rc.Width, rc.Height), 14f))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(hover ? 65 : 40, 10, 30, 34))) g.FillPath(sb, sp);
            Color fill, textColor;
            if (primary)
            {
                fill = hover ? Color.FromArgb(244, 180, 62) : Color.FromArgb(248, 200, 96);
                textColor = Color.FromArgb(74, 46, 6);
            }
            else
            {
                fill = hover ? Color.FromArgb(206, 240, 224) : Color.FromArgb(232, 247, 238);
                textColor = Color.FromArgb(15, 96, 90);
            }
            using (GraphicsPath bp = DrawUtil.RoundRect(rc, 14f))
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, bp);
            using (GraphicsPath hp = DrawUtil.RoundRect(new RectangleF(rc.X + 10, rc.Y + 4, rc.Width - 20, 7), 3.5f))
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(85, 255, 255, 255))) g.FillPath(hb, hp);
            using (GraphicsPath bp2 = DrawUtil.RoundRect(rc, 14f))
            using (Pen pen = new Pen(ink, hover ? 2.4f : 1.9f)) g.DrawPath(pen, bp2);
            using (Font f = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold, GraphicsUnit.Point))
            using (SolidBrush tb = new SolidBrush(textColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, tb, rc, sf);
            }
        }
    }

}
