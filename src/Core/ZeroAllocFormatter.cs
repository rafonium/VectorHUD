using System;
using TMPro;

namespace VectorHUD.Core
{
    /// <summary>
    /// Zero-allocation numeric, RSS-distance, angle, and duration formatter writing into a fixed char buffer
    /// and committing directly to TextMeshPro via SetCharArray (0 B/frame GC in steady state).
    /// </summary>
    public sealed class ZeroAllocFormatter
    {
        private readonly char[] _buf;
        private int _len;

        public ZeroAllocFormatter(int capacity = 64)
        {
            _buf = new char[capacity];
        }

        public char[] Buffer => _buf;
        public int Length => _len;

        public void Clear() => _len = 0;

        public void Append(char c)
        {
            if (_len < _buf.Length) _buf[_len++] = c;
        }

        public void Append(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            int n = s.Length;
            for (int i = 0; i < n && _len < _buf.Length; i++)
                _buf[_len++] = s[i];
        }

        public void AppendInt(long value, int minDigits = 1, bool thousands = false, bool forcePlus = false)
        {
            if (value < 0)
            {
                Append('-');
                value = value == long.MinValue ? long.MaxValue : -value;
            }
            else if (forcePlus)
            {
                Append('+');
            }

            // Write digits reversed into a small stack/local slice at end of scratch
            SpanWriteULong((ulong)value, minDigits, thousands);
        }

        private void SpanWriteULong(ulong v, int minDigits, bool thousands)
        {
            int start = _len;
            int digits = 0;
            do
            {
                if (thousands && digits > 0 && (digits % 3) == 0)
                    Append(',');
                Append((char)('0' + (v % 10)));
                v /= 10;
                digits++;
            } while (v > 0 || digits < minDigits);

            // Reverse written segment [start, _len - 1]
            int lo = start;
            int hi = _len - 1;
            while (lo < hi)
            {
                char tmp = _buf[lo];
                _buf[lo] = _buf[hi];
                _buf[hi] = tmp;
                lo++;
                hi--;
            }
        }

        public void AppendFixed(double value, int decimals, bool thousands = false, bool forcePlus = false, int minIntDigits = 1)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                Append("--");
                return;
            }

            if (value < 0.0)
            {
                Append('-');
                value = -value;
            }
            else if (forcePlus)
            {
                Append('+');
            }

            double scale = 1.0;
            for (int i = 0; i < decimals; i++) scale *= 10.0;

            double scaled = Math.Round(value * scale);
            ulong total = scaled >= (double)ulong.MaxValue ? ulong.MaxValue : (ulong)scaled;
            ulong div = (ulong)scale;
            ulong intPart = decimals > 0 ? total / div : total;
            ulong fracPart = decimals > 0 ? total % div : 0;

            SpanWriteULong(intPart, minIntDigits, thousands);
            if (decimals > 0)
            {
                Append('.');
                SpanWriteULong(fracPart, decimals, false);
            }
        }

        /// <summary>
        /// Formats distance in meters into either RSS AutoMetric (m / km / Mm / Gm)
        /// or Stock KSP style (whole meters up to 999,999 m, then K / M / G).
        /// Returns the unit string (constant literal — 0 allocation).
        /// </summary>
        public string FormatAltitudeNumber(double meters, bool stockKspStyle)
        {
            Clear();
            if (double.IsNaN(meters) || double.IsInfinity(meters))
            {
                Append("--");
                return string.Empty;
            }

            double abs = Math.Abs(meters);
            if (stockKspStyle)
            {
                if (abs < 1e6) { AppendFixed(meters, 0, true); return "m"; }
                if (abs < 1e9) { AppendFixed(meters / 1e3, 0, true); return "K"; }
                if (abs < 1e12) { AppendFixed(meters / 1e6, 0, true); return "M"; }
                AppendFixed(meters / 1e9, 0, true); return "G";
            }

            if (abs < 10000.0) { AppendFixed(meters, 1, true); return "m"; }
            if (abs < 1e7) { AppendFixed(meters / 1000.0, abs < 1e6 ? 2 : 1, true); return "km"; }
            if (abs < 1e10) { AppendFixed(meters / 1e6, 2, true); return "Mm"; }
            AppendFixed(meters / 1e9, 2, true); return "Gm";
        }

        public void FormatDistance(double meters, bool stockKspStyle = false)
        {
            string u = FormatAltitudeNumber(meters, stockKspStyle);
            if (u.Length > 0)
            {
                Append(' ');
                Append(u);
            }
        }

        public void FormatDurationCompact(double seconds, bool prefixTMinus = false)
        {
            Clear();
            AppendDurationCompact(seconds, prefixTMinus);
        }

        public void AppendDurationCompact(double seconds, bool prefixTMinus = false)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                Append("--");
                return;
            }

            if (prefixTMinus)
            {
                Append(seconds >= 0 ? "T-" : "T+");
            }
            else if (seconds < 0)
            {
                Append('-');
            }

            double abs = Math.Abs(seconds);
            long totalSec = (long)Math.Floor(abs);
            long days = totalSec / 86400;
            long hrs = (totalSec % 86400) / 3600;
            long mins = (totalSec % 3600) / 60;
            long secs = totalSec % 60;

            if (days > 0)
            {
                AppendInt(days, 2);
                Append('d');
                AppendInt(hrs, 2);
                Append('h');
            }
            else if (hrs > 0)
            {
                AppendInt(hrs, 2);
                Append('h');
                AppendInt(mins, 2);
                Append('m');
            }
            else
            {
                AppendInt(mins, 2);
                Append('m');
                AppendInt(secs, 2);
                Append('s');
            }
        }

        public void FormatClockHMS(double seconds, bool isMet)
        {
            Clear();
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                Append("--");
                return;
            }

            long total = (long)Math.Max(0.0, Math.Floor(seconds));
            long days = total / 86400;
            long hrs = (total % 86400) / 3600;
            long mins = (total % 3600) / 60;
            long secs = total % 60;

            Append(isMet ? "T+ " : "UT ");
            AppendInt(days, 2);
            Append("d ");
            AppendInt(hrs, 2);
            Append(':');
            AppendInt(mins, 2);
            Append(':');
            AppendInt(secs, 2);
        }

        public void FormatClockDays(double seconds, bool isMet)
        {
            Clear();
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                Append("--");
                return;
            }

            long total = (long)Math.Max(0.0, Math.Floor(seconds));
            long days = total / 86400;

            Append(isMet ? "T+ " : "UT ");
            AppendInt(days, 2);
            Append('d');
        }

        public void FormatClockTimeOnly(double seconds)
        {
            Clear();
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                Append("--:--:--");
                return;
            }

            long total = (long)Math.Max(0.0, Math.Floor(seconds));
            long hrs = (total % 86400) / 3600;
            long mins = (total % 3600) / 60;
            long secs = total % 60;

            AppendInt(hrs, 2);
            Append(':');
            AppendInt(mins, 2);
            Append(':');
            AppendInt(secs, 2);
        }

        public void Commit(TMP_Text target)
        {
            if (target != null)
                target.SetCharArray(_buf, 0, _len);
        }
    }
}
