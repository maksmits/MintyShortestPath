// Form1.cs - Dijkstra (Minty) + Ford-Fulkerson (Edmonds-Karp) visualization for directed graphs (WinForms .NET Framework)
// Replace your existing Form1.cs with this file. Keep existing Program.cs.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Drawing.Drawing2D;

namespace MintyShortestPath
{
    public partial class Form1 : Form
    {
        const string DefaultFileName = "graph.txt";

        int n = 0;
        List<Edge> edges = new List<Edge>();
        List<(int to, double w)>[] adj = null;
        double[] dist = null;
        int[] parent = null; // parent[v] = previous vertex on shortest path from source
        int source = 1;
        PointF[] nodePos = null;
        int radius = 22;
        HashSet<(int, int)> treeEdges = new HashSet<(int, int)>();
        int hoverNode = -1;

        // Ford-Fulkerson results
        double[] flowPerOriginal = null; // same index as edges list: flow value on that original directed edge
        HashSet<int> flowEdgeIndices = new HashSet<int>(); // indices of edges with flow > 0
        HashSet<int> minCutEdgeIndices = new HashSet<int>(); // original edges crossing min-cut (optional highlight)
        double maxFlowValue = 0.0;

        public Form1()
        {
            InitializeComponent();
            this.DoubleBuffered = true;
            this.Text = "Path Finder";
            this.ClientSize = new Size(1000, 650);

            // Buttons
            var btnLoad = new Button { Text = "Завантажити граф(Мінті)", Location = new Point(10, 10), AutoSize = true };
            btnLoad.Click += BtnLoad_Click;
            this.Controls.Add(btnLoad);

            var btnFF = new Button { Text = "Завантажити граф(Фалкерсон)", Location = new Point(200, 10), AutoSize = true };
            btnFF.Click += BtnFF_Click;
            this.Controls.Add(btnFF);

            var btnSave = new Button { Text = "Зерегти фото", Location = new Point(400, 10), AutoSize = true };
            btnSave.Click += BtnSave_Click;
            this.Controls.Add(btnSave);

            var btnChoose = new Button { Text = "Обрати файл...", Location = new Point(540, 10), AutoSize = true };
            btnChoose.Click += BtnChoose_Click;
            this.Controls.Add(btnChoose);

            var lbl = new Label { Text = $"Обраний файл: {DefaultFileName}", Location = new Point(700, 13), AutoSize = true };
            lbl.Name = "lblInput";
            this.Controls.Add(lbl);

            this.Paint += Form1_Paint;
            this.MouseMove += Form1_MouseMove;
            this.Resize += (s, e) => { if (nodePos != null) LayoutNodes(); Invalidate(); };
        }

        private void BtnChoose_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "Text files|*.txt|All files|*.*";
                ofd.InitialDirectory = AppDomain.CurrentDomain.BaseDirectory;
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    var lbl = this.Controls.Find("lblInput", false).FirstOrDefault() as Label;
                    if (lbl != null) lbl.Text = $"Input file: {Path.GetFileName(ofd.FileName)}";
                    try
                    {
                        LoadGraphFromFile(ofd.FileName);
                        RunDijkstra();
                        // clear any FF visualization until user presses FF
                        flowPerOriginal = null;
                        flowEdgeIndices.Clear();
                        minCutEdgeIndices.Clear();
                        maxFlowValue = 0;
                        Invalidate();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Error: " + ex.Message);
                    }
                }
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            using (Bitmap bmp = new Bitmap(this.ClientSize.Width, this.ClientSize.Height))
            {
                this.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "graph_snapshot.png");
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                MessageBox.Show("Saved: " + path);
            }
        }

        private void BtnLoad_Click(object sender, EventArgs e)
        {
            try
            {
                string pathExe = AppDomain.CurrentDomain.BaseDirectory;
                string path = Path.Combine(pathExe, DefaultFileName);
                if (!File.Exists(path))
                {
                    MessageBox.Show($"Input file not found: {path}\nCreate graph.txt next to the exe (see sample in comments).", "File missing", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                LoadGraphFromFile(path);
                RunDijkstra();
                // clear any FF visualization until user presses FF
                flowPerOriginal = null;
                flowEdgeIndices.Clear();
                minCutEdgeIndices.Clear();
                maxFlowValue = 0;
                Invalidate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private void BtnFF_Click(object sender, EventArgs e)
        {
            try
            {
                if (n == 0) { MessageBox.Show("Завантажте граф спочатку."); return; }
                RunFordFulkerson();
                // When FF finishes, show results on screen
                Invalidate();
                MessageBox.Show($"Максимальний потік (джерело={source}, стік={n}) = {maxFlowValue}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error in Ford-Fulkerson: " + ex.Message);
            }
        }

        private void LoadGraphFromFile(string path)
        {
            var lines = File.ReadAllLines(path)
                .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith("#")).ToArray();
            if (lines.Length == 0) throw new Exception("Empty file");

            // Accept two formats:
            // 1) single-line header: n m s  (like earlier)
            // 2) alternativе: first line n, second m, third s optional, following m lines edges
            var header = lines[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int lineIndex = 1;
            if (header.Length >= 2)
            {
                // n m [s]
                n = int.Parse(header[0]);
                int m = int.Parse(header[1]);
                if (header.Length >= 3) source = int.Parse(header[2]); else source = 1;

                edges.Clear();
                for (int i = 1; i < Math.Min(lines.Length, 1 + m); i++)
                {
                    var parts = lines[i].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 3) continue;
                    int u = int.Parse(parts[0]);
                    int v = int.Parse(parts[1]);
                    double w = double.Parse(parts[2]);
                    edges.Add(new Edge { From = u - 1, To = v - 1, W = w });
                }
            }
            else
            {
                // older alternative format: first line = n, second line = m, then edges (from to w) ; optional source at third line
                n = int.Parse(lines[0].Trim());
                if (lines.Length < 2) throw new Exception("Missing m line");
                int m = int.Parse(lines[1].Trim());
                // optional source on line 2 or 3
                int startLine = 2;
                if (lines.Length > 2)
                {
                    var maybe = lines[2].Trim();
                    var parts = maybe.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 1 && lines.Length >= 3 + m)
                    {
                        source = int.Parse(parts[0]);
                        startLine = 3;
                    }
                }
                edges.Clear();
                for (int i = 0; i < m; i++)
                {
                    var parts = lines[startLine + i].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 3) continue;
                    int u = int.Parse(parts[0]);
                    int v = int.Parse(parts[1]);
                    double w = double.Parse(parts[2]);
                    edges.Add(new Edge { From = u - 1, To = v - 1, W = w });
                }
            }

            // adjacency lists - directed: only add from->to (for Dijkstra)
            adj = new List<(int to, double w)>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<(int, double)>();
            foreach (var e in edges)
            {
                if (e.From < 0 || e.From >= n || e.To < 0 || e.To >= n) continue;
                adj[e.From].Add((e.To, e.W));
            }

            // reset visualization state
            treeEdges.Clear();
            flowPerOriginal = null;
            flowEdgeIndices.Clear();
            minCutEdgeIndices.Clear();
            maxFlowValue = 0;

            LayoutNodes();
        }

        private void LayoutNodes()
        {
            // compute node positions on circle
            nodePos = new PointF[n];
            float cx = this.ClientSize.Width / 2f;
            float cy = (this.ClientSize.Height + 60) / 2f; // leave top for buttons
            float rad = Math.Min(this.ClientSize.Width, this.ClientSize.Height) * 0.38f;
            for (int i = 0; i < n; i++)
            {
                double ang = 2 * Math.PI * i / n - Math.PI / 2;
                nodePos[i] = new PointF(cx + (float)(rad * Math.Cos(ang)), cy + (float)(rad * Math.Sin(ang)));
            }
        }

        private void RunDijkstra()
        {
            if (n == 0) return;

            dist = new double[n];
            parent = new int[n];
            for (int i = 0; i < n; i++) { dist[i] = double.PositiveInfinity; parent[i] = -1; }
            int s = Math.Max(0, Math.Min(n - 1, source - 1));
            dist[s] = 0;
            var cmp = Comparer<(double d, int v, long id)>.Create((a, b) =>
            {
                int c = a.d.CompareTo(b.d);
                if (c != 0) return c;
                c = a.v.CompareTo(b.v);
                if (c != 0) return c;
                return a.id.CompareTo(b.id);
            });
            var set = new SortedSet<(double d, int v, long id)>(cmp);
            long idgen = 0;
            set.Add((0, s, idgen++));
            while (set.Count > 0)
            {
                var cur = set.Min; set.Remove(cur);
                double dcur = cur.d; int v = cur.v;
                if (dcur != dist[v]) continue;
                foreach (var nx in adj[v])
                {
                    int to = nx.to; double w = nx.w;
                    if (dist[to] > dist[v] + w)
                    {
                        dist[to] = dist[v] + w;
                        parent[to] = v;
                        set.Add((dist[to], to, idgen++));
                    }
                }
            }

            treeEdges.Clear();
            for (int v = 0; v < n; v++)
            {
                int p = parent[v];
                if (p >= 0) treeEdges.Add((p, v));
            }
        }

        class FFEdge
        {
            public int From;
            public int To;
            public double Cap;
            public double Flow;
            public int ReverseIdx; // ДОДАНО: явне посилання на зворотне ребро

            public FFEdge(int u, int v, double c)
            {
                From = u; To = v; Cap = c; Flow = 0;
                ReverseIdx = -1; // ініціалізуємо пізніше
            }

            public double Residual() => Cap - Flow;
        }

        private void RunFordFulkerson()
        {
            // --- Очищення візуалізації Minty/Dijkstra ---
            treeEdges.Clear();
            dist = null;
            parent = null;
            Invalidate();

            // Перевірка базових умов
            if (n == 0 || edges == null || edges.Count == 0) return;

            int s = Math.Max(0, Math.Min(n - 1, source - 1));
            int t = n - 1;

            // Перевірка, що джерело != стік
            if (s == t)
            {
                maxFlowValue = 0;
                flowPerOriginal = new double[edges.Count];
                flowEdgeIndices.Clear();
                minCutEdgeIndices.Clear();
                return;
            }

            var ffEdges = new List<FFEdge>();
            var ffAdj = new List<int>[n];
            for (int i = 0; i < n; i++)
                ffAdj[i] = new List<int>();

            List<int> originalToForwardIdx = new List<int>(edges.Count);

            // ВИПРАВЛЕНО: явне встановлення зворотних посилань
            void AddFFEdge(int u, int v, double cap)
            {
                int fwdIdx = ffEdges.Count;
                int revIdx = ffEdges.Count + 1;

                var fwdEdge = new FFEdge(u, v, cap);
                var revEdge = new FFEdge(v, u, 0.0);

                fwdEdge.ReverseIdx = revIdx;
                revEdge.ReverseIdx = fwdIdx;

                ffEdges.Add(fwdEdge);
                ffEdges.Add(revEdge);

                ffAdj[u].Add(fwdIdx);
                ffAdj[v].Add(revIdx);
            }

            // Побудова графа потоків з оригінальних ребер
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.From < 0 || e.From >= n || e.To < 0 || e.To >= n)
                {
                    originalToForwardIdx.Add(-1);
                    continue;
                }
                int fwdIdx = ffEdges.Count;
                AddFFEdge(e.From, e.To, e.W);
                originalToForwardIdx.Add(fwdIdx);
            }

            // Edmonds-Karp: BFS для пошуку найкоротших доповнюючих шляхів
            double maxFlow = 0.0;
            const double EPS = 1e-9;
            int iterations = 0;
            const int MAX_ITERATIONS = 100000; // запобігання нескінченному циклу

            while (iterations++ < MAX_ITERATIONS)
            {
                var parentEdge = Enumerable.Repeat(-1, n).ToArray();
                var q = new Queue<int>();
                q.Enqueue(s);
                parentEdge[s] = -2; // маркер джерела

                bool foundPath = false;

                // ВИПРАВЛЕНО: BFS без передчасного виходу
                while (q.Count > 0)
                {
                    int u = q.Dequeue();

                    // Якщо вже знайшли шлях, продовжуємо (BFS знайде найкоротший)
                    if (foundPath && u != t) continue;

                    foreach (int ei in ffAdj[u])
                    {
                        var e = ffEdges[ei];
                        if (parentEdge[e.To] == -1 && e.Residual() > EPS)
                        {
                            parentEdge[e.To] = ei;
                            if (e.To == t)
                            {
                                foundPath = true;
                                // НЕ виходимо з циклу - даємо BFS завершити рівень
                            }
                            else
                            {
                                q.Enqueue(e.To);
                            }
                        }
                    }
                }

                // Якщо не знайшли шлях до стоку
                if (parentEdge[t] == -1) break;

                // Знаходимо мінімальну залишкову пропускну здатність (bottleneck)
                double bottleneck = double.PositiveInfinity;
                int cur = t;
                while (cur != s)
                {
                    int ei = parentEdge[cur];
                    if (ei < 0 || ei >= ffEdges.Count) break; // безпека

                    var e = ffEdges[ei];
                    bottleneck = Math.Min(bottleneck, e.Residual());
                    cur = e.From;
                }

                if (bottleneck <= EPS) break;

                // Застосовуємо доповнення вздовж шляху
                cur = t;
                while (cur != s)
                {
                    int ei = parentEdge[cur];
                    if (ei < 0 || ei >= ffEdges.Count) break;

                    var fwdEdge = ffEdges[ei];
                    var revEdge = ffEdges[fwdEdge.ReverseIdx]; // ВИПРАВЛЕНО: використовуємо явне посилання

                    fwdEdge.Flow += bottleneck;
                    revEdge.Flow -= bottleneck;

                    cur = fwdEdge.From;
                }

                maxFlow += bottleneck;
            }

            // Переносимо потоки назад до оригінальних ребер
            flowPerOriginal = new double[edges.Count];
            flowEdgeIndices.Clear();

            for (int i = 0; i < edges.Count; i++)
            {
                int fwdIdx = originalToForwardIdx[i];
                if (fwdIdx >= 0 && fwdIdx < ffEdges.Count)
                {
                    double fl = ffEdges[fwdIdx].Flow;
                    // Округлення малих значень до 0
                    if (Math.Abs(fl) < EPS) fl = 0;
                    flowPerOriginal[i] = fl;
                    if (fl > EPS) flowEdgeIndices.Add(i);
                }
                else
                {
                    flowPerOriginal[i] = 0;
                }
            }

            maxFlowValue = maxFlow;

            // Обчислення мінімального розрізу (S = досяжні вершини в залишковій мережі)
            minCutEdgeIndices.Clear();
            var visited = new bool[n];
            var q2 = new Queue<int>();
            q2.Enqueue(s);
            visited[s] = true;

            while (q2.Count > 0)
            {
                int u = q2.Dequeue();
                foreach (int ei in ffAdj[u])
                {
                    var e = ffEdges[ei];
                    if (!visited[e.To] && e.Residual() > EPS)
                    {
                        visited[e.To] = true;
                        q2.Enqueue(e.To);
                    }
                }
            }

            // Мінімальний розріз = ребра з visited[u] -> !visited[v] з позитивною пропускністю
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.From >= 0 && e.From < n && e.To >= 0 && e.To < n)
                {
                    if (visited[e.From] && !visited[e.To] && e.W > EPS)
                    {
                        minCutEdgeIndices.Add(i);
                    }
                }
            }
        }

        private void Form1_MouseMove(object sender, MouseEventArgs e)
        {
            int newHover = -1;
            if (nodePos != null)
            {
                for (int i = 0; i < n; i++)
                {
                    var p = nodePos[i];
                    float dx = e.X - p.X; float dy = e.Y - p.Y;
                    if (dx * dx + dy * dy <= radius * radius) { newHover = i; break; }
                }
            }
            if (newHover != hoverNode) { hoverNode = newHover; Invalidate(); }
        }

        private void Form1_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            if (nodePos == null) return;

            // draw edges (directed)
            for (int idx = 0; idx < edges.Count; idx++)
            {
                var ed = edges[idx];
                if (ed.From < 0 || ed.From >= n || ed.To < 0 || ed.To >= n) continue;
                var a = nodePos[ed.From];
                var b = nodePos[ed.To];
                bool isTree = treeEdges.Contains((ed.From, ed.To));
                bool hasReverse = edges.Any(x => x.From == ed.To && x.To == ed.From);
                bool hasFlow = (flowPerOriginal != null && idx >= 0 && idx < flowPerOriginal.Length && flowPerOriginal[idx] > 1e-9);
                bool isCutEdge = minCutEdgeIndices.Contains(idx);

                float penWidth = isTree ? 3f : 1.4f;
                Color edgeColor = Color.Black;

                // priority: if Dijkstra tree edge -> red; else if FF flow -> blue; else black
                if (isTree) edgeColor = Color.Red; // Minty / Dijkstra = red
                else if (hasFlow) edgeColor = Color.DodgerBlue; // flows = blue
                else edgeColor = Color.Black;

                // If edge is in min-cut, draw a bit bolder and purple (optional)
                if (isCutEdge)
                {
                    edgeColor = Color.Purple;
                    penWidth = Math.Max(penWidth, 3.2f);
                }

                var pen = new Pen(edgeColor, penWidth) { EndCap = LineCap.Flat };

                if (hasReverse)
                {
                    DrawCurvedArrow(g, a, b, pen, ed.W, offset: 18f, showFlow: hasFlow ? flowPerOriginal[idx] : (double?)null);
                }
                else
                {
                    DrawStraightArrow(g, a, b, pen, ed.W, showFlow: hasFlow ? flowPerOriginal[idx] : (double?)null);
                }

                pen.Dispose();
            }

            // draw nodes
            for (int i = 0; i < n; i++)
            {
                var p = nodePos[i];
                var rect = new RectangleF(p.X - radius, p.Y - radius, radius * 2, radius * 2);
                g.FillEllipse(Brushes.LightGoldenrodYellow, rect);
                g.DrawEllipse(Pens.Black, rect);
                string label = (i + 1).ToString();
                var sz = g.MeasureString(label, this.Font);
                g.DrawString(label, this.Font, Brushes.Black, p.X - sz.Width / 2, p.Y - sz.Height / 2);
            }

            // hover tooltip - show distance and (if FF run) outgoing flows summary
            if (hoverNode >= 0 && hoverNode < n)
            {
                string info = "Node " + (hoverNode + 1) + "\n";
                if (dist != null)
                {
                    info += "Dist = ";
                    info += double.IsInfinity(dist[hoverNode]) ? "INF" : dist[hoverNode].ToString();
                }
                if (flowPerOriginal != null)
                {
                    // show total outgoing flow from this node
                    double outFlow = 0;
                    for (int i = 0; i < edges.Count; i++)
                    {
                        if (edges[i].From == hoverNode && flowPerOriginal != null) outFlow += flowPerOriginal[i];
                    }
                    info += "\nOutFlow = " + outFlow.ToString();
                }

                var p = nodePos[hoverNode];
                var sz = g.MeasureString(info, this.Font);
                var box = new RectangleF(p.X + radius + 8, p.Y - sz.Height / 2, sz.Width + 8, sz.Height + 6);
                g.FillRectangle(Brushes.LightYellow, box);
                g.DrawRectangle(Pens.Black, box.X, box.Y, box.Width, box.Height);
                g.DrawString(info, this.Font, Brushes.Black, box.X + 4, box.Y + 3);
            }

            // legend
            int lx = 10, ly = this.ClientSize.Height - 60;
            g.DrawString("Легенда:", this.Font, Brushes.Black, lx, ly);
            ly += 16;
            // Minty
            using (var pRed = new Pen(Color.Red, 3f))
            {
                g.DrawLine(pRed, lx + 60, ly + 6, lx + 110, ly + 6);
            }
            g.DrawString("Дерево найкоротшого шляху", this.Font, Brushes.Black, lx + 120, ly - 6);
            ly += 20;
            // Flow
            using (var pBlue = new Pen(Color.DodgerBlue, 3f))
            {
                g.DrawLine(pBlue, lx + 60, ly + 6, lx + 110, ly + 6);
            }
            g.DrawString("Потік (cap/flow shown on edge)", this.Font, Brushes.Black, lx + 120, ly - 6);
            ly += 20;
            // Min-cut
            using (var pPurple = new Pen(Color.Purple, 3.2f))
            {
                g.DrawLine(pPurple, lx + 60, ly + 6, lx + 110, ly + 6);
            }
            g.DrawString("Min-cut edges", this.Font, Brushes.Black, lx + 120, ly - 6);

            // show max flow value if available
            if (flowPerOriginal != null)
            {
                string mf = $"Max flow (s={source}, t={n}) = {maxFlowValue}";
                var mfsz = g.MeasureString(mf, this.Font);
                g.FillRectangle(Brushes.White, this.ClientSize.Width - mfsz.Width - 12, 10, mfsz.Width + 8, mfsz.Height + 6);
                g.DrawString(mf, this.Font, Brushes.Black, this.ClientSize.Width - mfsz.Width - 8, 13);
            }
        }

        private void DrawStraightArrow(Graphics g, PointF a, PointF b, Pen pen, double weight, double? showFlow = null)
        {
            // Shift start and end points away from the node centres so the arrow meets circle edge
            var dir = new PointF(b.X - a.X, b.Y - a.Y);
            float len = (float)Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            if (len < 0.001f) return;
            dir.X /= len; dir.Y /= len;
            float startOffset = radius + 2;
            float endOffset = radius + 6; // leave space for arrowhead
            var p1 = new PointF(a.X + dir.X * startOffset, a.Y + dir.Y * startOffset);
            var p2 = new PointF(b.X - dir.X * endOffset, b.Y - dir.Y * endOffset);

            g.DrawLine(pen, p1, p2);
            DrawArrowHead(g, p1, p2, pen);

            // weight label at midpoint
            float mx = (p1.X + p2.X) / 2f;
            float my = (p1.Y + p2.Y) / 2f;
            string label = weight.ToString();
            if (showFlow.HasValue)
            {
                label = $"{weight}/{showFlow.Value}";
            }
            DrawWeightLabel(g, label, mx, my);
        }

        private void DrawCurvedArrow(Graphics g, PointF a, PointF b, Pen pen, double weight, float offset, double? showFlow = null)
        {
            // Draw Bezier curve from a->b with perpendicular control offset to separate from reverse edge
            var dir = new PointF(b.X - a.X, b.Y - a.Y);
            float len = (float)Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            if (len < 0.001f) return;
            dir.X /= len; dir.Y /= len;
            var normal = new PointF(-dir.Y, dir.X);

            float startOffset = radius + 2;
            float endOffset = radius + 6;
            var p1 = new PointF(a.X + dir.X * startOffset, a.Y + dir.Y * startOffset);
            var p2 = new PointF(b.X - dir.X * endOffset, b.Y - dir.Y * endOffset);

            var mid = new PointF((p1.X + p2.X) / 2f, (p1.Y + p2.Y) / 2f);
            var ctrl = new PointF(mid.X + normal.X * offset, mid.Y + normal.Y * offset);

            var path = new GraphicsPath();
            path.AddBezier(p1, ctrl, ctrl, p2); // quadratic-like using two control points equal
            g.DrawPath(pen, path);

            // arrowhead: compute tangent at end of Bezier (approx)
            var tangent = new PointF(p2.X - ctrl.X, p2.Y - ctrl.Y);
            var arrowBase = p2;
            DrawArrowHeadByTangent(g, arrowBase, tangent, pen);

            // weight label near curve (slightly shifted towards ctrl)
            string label = weight.ToString();
            if (showFlow.HasValue)
            {
                label = $"{weight}/{showFlow.Value}";
            }
            DrawWeightLabel(g, label, (mid.X + ctrl.X) / 2f, (mid.Y + ctrl.Y) / 2f);
        }

        private void DrawWeightLabel(Graphics g, string text, float x, float y)
        {
            var sz = g.MeasureString(text, this.Font);
            var rect = new RectangleF(x - sz.Width / 2 - 3, y - sz.Height / 2 - 2, sz.Width + 6, sz.Height + 4);
            g.FillRectangle(Brushes.White, rect);
            g.DrawRectangle(Pens.Black, rect.X, rect.Y, rect.Width, rect.Height);
            g.DrawString(text, this.Font, Brushes.Black, rect.X + 3, rect.Y + 2);
        }

        private void DrawArrowHead(Graphics g, PointF from, PointF to, Pen pen)
        {
            // draw triangular arrowhead at 'to'; base oriented using line from 'from' to 'to'
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.001f) return;
            dx /= len; dy /= len;
            var nx = -dy; var ny = dx;
            float size = 10f + pen.Width; // scale with pen width
            var p1 = new PointF(to.X, to.Y);
            var p2 = new PointF(to.X - dx * size + nx * (size / 2f), to.Y - dy * size + ny * (size / 2f));
            var p3 = new PointF(to.X - dx * size - nx * (size / 2f), to.Y - dy * size - ny * (size / 2f));
            using (var brush = new SolidBrush(pen.Color))
            {
                g.FillPolygon(brush, new[] { p1, p2, p3 });
            }
        }

        private void DrawArrowHeadByTangent(Graphics g, PointF tip, PointF tangent, Pen pen)
        {
            float len = (float)Math.Sqrt(tangent.X * tangent.X + tangent.Y * tangent.Y);
            if (len < 0.001f) return;
            var dx = tangent.X / len;
            var dy = tangent.Y / len;
            var nx = -dy; var ny = dx;
            float size = 10f + pen.Width;
            var p1 = new PointF(tip.X, tip.Y);
            var p2 = new PointF(tip.X - dx * size + nx * (size / 2f), tip.Y - dy * size + ny * (size / 2f));
            var p3 = new PointF(tip.X - dx * size - nx * (size / 2f), tip.Y - dy * size - ny * (size / 2f));
            using (var brush = new SolidBrush(pen.Color))
            {
                g.FillPolygon(brush, new[] { p1, p2, p3 });
            }
        }
    }

    public class Edge
    {
        public int From;
        public int To;
        public double W; // weight or capacity depending on algorithm
    }

    // Minimal InitializeComponent to avoid Designer dependency
    partial class Form1
    {
        private void InitializeComponent()
        {
            this.SuspendLayout();
            // 
            // Form1
            // 
            this.ClientSize = new System.Drawing.Size(1000, 650);
            this.Name = "Form1";
            this.ResumeLayout(false);

        }
    }
}
