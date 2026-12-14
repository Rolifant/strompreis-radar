using System;
using System.Drawing;
using System.Windows.Forms;

namespace StrompreisRadar
{
    class SettingsForm : Form
    {
        public Settings Result;
        public bool Autostart;
        readonly RadioButton rbGross, rbNet;
        readonly NumericUpDown nSur, nVat, nThr, nWin, nLead, nShift, nQFrom, nQTo;
        readonly CheckBox cbSurGross, cbDA, cbCW, cbBT, cbNeg, cbFS, cbBusy, cbTray, cbAuto;
        readonly TableLayoutPanel t;

        public SettingsForm(Settings s, bool autostart)
        {
            Result = s;
            Text = "Einstellungen – " + Program.AppName;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Card; ForeColor = Theme.Text;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(18, 14, 18, 14);

            t = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(t);

            Section("Preis");
            rbGross = new RadioButton { Text = "Endpreis brutto", AutoSize = true, Checked = s.ShowGross };
            rbNet = new RadioButton { Text = "Börsenpreis netto", AutoSize = true, Checked = !s.ShowGross };
            Row("Anzeige", Flow(rbGross, rbNet));
            nSur = Num(0, 80, 2, 0.01m, s.SurchargeCt);
            cbSurGross = new CheckBox { Text = "Wert ist bereits brutto", AutoSize = true, Checked = s.SurchargeIsGross };
            Row("Aufschlag", Flow(nSur, Lbl("ct/kWh"), cbSurGross));
            nVat = Num(0, 30, 0, 1, s.VatPercent);
            Row("MwSt.", Flow(nVat, Lbl("%")));
            Row("", Note("Aufschlag = feste Bestandteile je kWh laut Rabot-Vertrag: Netzentgelt, Stromsteuer, Umlagen,\n"
                + "Konzessionsabgabe, Rabot-Anteil. Grundgebühr und Messstellenbetrieb nicht einrechnen.\n"
                + "Endpreis = (Börse + Aufschlag) \u00D7 (1 + MwSt.), bei Brutto-Aufschlag Börse \u00D7 (1 + MwSt.) + Aufschlag."));
            nThr = Num(-50, 200, 1, 0.5m, s.CheapThresholdCt);
            Row("Günstig-Schwelle", Flow(nThr, Lbl("ct/kWh Endpreis brutto")));
            nWin = Num(1, 12, 0, 1, s.WindowHours);
            Row("Günstiges Fenster", Flow(nWin, Lbl("Stunden am Stück (etwa Waschmaschine, E-Auto)")));

            Section("Dezent nach vorne kommen");
            cbDA = Chk("neue Day-Ahead-Preise für morgen (meist gegen 13 Uhr)", s.PopDayAhead);
            cbCW = Chk("Beginn des günstigsten Fensters", s.PopCheapWindow);
            cbBT = Chk("Endpreis fällt unter die Günstig-Schwelle", s.PopBelowThreshold);
            cbNeg = Chk("negative Börsenpreise", s.PopNegative);
            cbFS = Chk("Prognoseänderung ab", s.PopForecastShift);
            nShift = Num(0.5m, 30, 1, 0.5m, s.ForecastShiftCt);
            nLead = Num(5, 180, 0, 5, s.LeadMinutes);
            Row("Anlässe", cbDA);
            Row("", cbCW);
            Row("", cbBT);
            Row("", cbNeg);
            Row("", Flow(cbFS, nShift, Lbl("ct/kWh im Tagesmittel")));
            Row("Vorlauf", Flow(nLead, Lbl("Minuten vor Fenster- bzw. Schwellenbeginn")));
            nQFrom = Num(0, 23, 0, 1, s.QuietFrom);
            nQTo = Num(0, 23, 0, 1, s.QuietTo);
            Row("Ruhezeit", Flow(Lbl("von"), nQFrom, Lbl("bis"), nQTo, Lbl("Uhr (gleiche Werte = keine Ruhezeit)")));
            cbBusy = Chk("nicht bei Vollbild, Präsentation oder gesperrtem Bildschirm (wird nachgeholt)", s.RespectBusy);
            Row("", cbBusy);

            Section("Programm");
            cbTray = Chk("Schließen (X) und Esc legen die App in den Infobereich", s.TrayOnClose);
            cbAuto = Chk("mit Windows starten (unsichtbar im Infobereich)", autostart);
            Row("Fenster", cbTray);
            Row("Autostart", cbAuto);

            Button ok = new Button { Text = "Übernehmen", DialogResult = DialogResult.OK, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Theme.Ink, Padding = new Padding(10, 2, 10, 2) };
            ok.FlatAppearance.BorderSize = 0;
            Button cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.CardHi, ForeColor = Theme.Text, Padding = new Padding(10, 2, 10, 2) };
            cancel.FlatAppearance.BorderColor = Theme.Line;
            FlowLayoutPanel btns = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
            btns.Controls.Add(cancel);
            btns.Controls.Add(ok);
            t.Controls.Add(btns, 0, t.RowCount);
            t.SetColumnSpan(btns, 2);
            t.RowCount++;
            AcceptButton = ok;
            CancelButton = cancel;
            ok.Click += delegate { Collect(); };
        }

        void Collect()
        {
            Result.ShowGross = rbGross.Checked;
            Result.SurchargeCt = (double)nSur.Value;
            Result.SurchargeIsGross = cbSurGross.Checked;
            Result.VatPercent = (double)nVat.Value;
            Result.CheapThresholdCt = (double)nThr.Value;
            Result.WindowHours = (int)nWin.Value;
            Result.PopDayAhead = cbDA.Checked;
            Result.PopCheapWindow = cbCW.Checked;
            Result.PopBelowThreshold = cbBT.Checked;
            Result.LeadMinutes = (int)nLead.Value;
            Result.PopNegative = cbNeg.Checked;
            Result.PopForecastShift = cbFS.Checked;
            Result.ForecastShiftCt = (double)nShift.Value;
            Result.QuietFrom = (int)nQFrom.Value;
            Result.QuietTo = (int)nQTo.Value;
            Result.RespectBusy = cbBusy.Checked;
            Result.TrayOnClose = cbTray.Checked;
            Autostart = cbAuto.Checked;
        }

        // ---- Layout-Helfer ----

        void Section(string title)
        {
            Label l = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Accent, Margin = new Padding(0, t.RowCount == 0 ? 0 : 14, 0, 6) };
            t.Controls.Add(l, 0, t.RowCount);
            t.SetColumnSpan(l, 2);
            t.RowCount++;
        }

        void Row(string label, Control c)
        {
            Label l = new Label { Text = label, AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(0, 7, 16, 2) };
            if (c is CheckBox) c.Margin = new Padding(0, 4, 0, 2);
            t.Controls.Add(l, 0, t.RowCount);
            t.Controls.Add(c, 1, t.RowCount);
            t.RowCount++;
        }

        void Full(Control c)
        {
            c.Margin = new Padding(0, 2, 0, 2);
            t.Controls.Add(c, 0, t.RowCount);
            t.SetColumnSpan(c, 2);
            t.RowCount++;
        }

        static Label Note(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Theme.Faint, Margin = new Padding(0, 2, 0, 8) };
        }

        static Label Lbl(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 4, 0) };
        }

        static CheckBox Chk(string text, bool v)
        {
            return new CheckBox { Text = text, AutoSize = true, Checked = v, ForeColor = Theme.Text };
        }

        static NumericUpDown Num(decimal min, decimal max, int decimals, decimal inc, double value)
        {
            NumericUpDown n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = inc, Width = 76, BackColor = Theme.CardHi, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Left };
            decimal v = (decimal)value;
            if (v < min) v = min;
            if (v > max) v = max;
            n.Value = v;
            return n;
        }

        static FlowLayoutPanel Flow(params Control[] cs)
        {
            FlowLayoutPanel p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            foreach (Control c in cs)
            {
                if (c.Margin == Padding.Empty || c is NumericUpDown || c is RadioButton || c is CheckBox) c.Margin = new Padding(0, 3, 10, 0);
                p.Controls.Add(c);
            }
            return p;
        }
    }
}
