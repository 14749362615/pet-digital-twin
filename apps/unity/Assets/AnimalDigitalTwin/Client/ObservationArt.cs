using UnityEngine;

namespace AnimalTwin
{
    internal static class ObservationArt
    {
        internal static readonly Color Ink = new Color32(42, 54, 41, 255);
        internal static readonly Color Muted = new Color32(81, 94, 75, 255);
        internal static readonly Color Leaf = new Color32(54, 86, 61, 255);
        internal static readonly Color Paper = new Color32(246, 241, 229, 255);
        internal static readonly Color White = new Color32(255, 253, 245, 255);
        internal static readonly Color Line = new Color32(192, 191, 168, 255);
        internal static readonly Color Sage = new Color32(221, 232, 209, 255);

        public static void Box(Rect r, Color color, float corner = 0)
        {
            if (Event.current.type != EventType.Repaint || r.width <= 0 || r.height <= 0) return;
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, corner);
        }
        public static void Surface(Rect r, Color fill, Color border, float corner = 8)
        {
            Box(r, border, corner);
            Box(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), fill, Mathf.Max(0, corner - 1));
        }
        static void Stroke(float ax, float ay, float bx, float by, Color color, float weight)
        {
            Vector2 start = new Vector2(ax, ay), end = new Vector2(bx, by);
            var old = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(by - ay, bx - ax) * Mathf.Rad2Deg, start);
            Box(new Rect(ax, ay - weight * .5f, Vector2.Distance(start, end), weight), color, weight / 2);
            GUI.matrix = old;
        }
        public enum Mark { House, Overview, Return, More, Right, Left, Close, Clock }
        public static void Icon(Mark type, Rect rect, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            float k = Mathf.Min(rect.width, rect.height) / 24f;
            float x = rect.center.x - 12 * k, y = rect.center.y - 12 * k;
            void LineAt(float ax, float ay, float bx, float by) =>
                Stroke(x + ax * k, y + ay * k, x + bx * k, y + by * k, c, 1.8f * k);
            void Dot(float px, float py, float d) =>
                Box(new Rect(x + (px - d / 2) * k, y + (py - d / 2) * k, d * k, d * k), c, d * k / 2);
            void Ring(float px, float py, float d)
            {
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI / 8, b = (i + 1) * Mathf.PI / 8;
                    LineAt(px + Mathf.Cos(a) * d, py + Mathf.Sin(a) * d, px + Mathf.Cos(b) * d, py + Mathf.Sin(b) * d);
                }
            }
            switch (type)
            {
                case Mark.House:
                    LineAt(2, 11, 12, 3); LineAt(12, 3, 22, 11);
                    LineAt(5, 9, 5, 21); LineAt(5, 21, 19, 21); LineAt(19, 21, 19, 9);
                    LineAt(10, 21, 10, 15); LineAt(10, 15, 14, 15); LineAt(14, 15, 14, 21);
                    break;
                case Mark.Overview:
                    LineAt(3, 9, 3, 4); LineAt(3, 4, 8, 4); LineAt(16, 4, 21, 4); LineAt(21, 4, 21, 9);
                    LineAt(3, 15, 3, 20); LineAt(3, 20, 8, 20); LineAt(16, 20, 21, 20); LineAt(21, 20, 21, 15);
                    break;
                case Mark.Return:
                    Ring(12, 12, 7); LineAt(12, 1, 12, 6); LineAt(12, 18, 12, 23);
                    LineAt(1, 12, 6, 12); LineAt(18, 12, 23, 12); Dot(12, 12, 3);
                    break;
                case Mark.More:
                    Dot(4, 12, 3); Dot(12, 12, 3); Dot(20, 12, 3);
                    break;
                case Mark.Right: LineAt(9, 5, 16, 12); LineAt(16, 12, 9, 19); break;
                case Mark.Left: LineAt(15, 5, 8, 12); LineAt(8, 12, 15, 19); break;
                case Mark.Close: LineAt(5, 5, 19, 19); LineAt(19, 5, 5, 19); break;
                case Mark.Clock:
                    Ring(12, 12, 9); LineAt(12, 5, 12, 12); LineAt(12, 12, 16, 14); break;
            }
        }
    }
}
