using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;

namespace PAGold.RevitTools.Detalhamento
{
    public sealed class AutoPackage
    {
        public string Item { get; set; }
        public string Status { get; set; }
        public string SheetNumber { get; set; }
        public long SheetId { get; set; }
        public int Quantity { get; set; }
        public int Dimensions { get; set; }
        public int ExtractedContourDimensions { get; set; }
        public int HoleCount { get; set; }
        public List<long> SourceIds { get; set; } = new List<long>();
        public List<long> ViewIds { get; set; } = new List<long>();
        public List<string> Review { get; set; } = new List<string>();
        internal readonly Dictionary<long,double> ExpectedDimensions = new Dictionary<long,double>();
        internal readonly HashSet<long> AngularDimensions = new HashSet<long>();
    }
    public sealed class AutoReport
    {
        public string Document { get; set; }
        public int NamedPlates { get; set; }
        public int UnnamedPlates { get; set; }
        public int Created { get; set; }
        public int Unchanged { get; set; }
        public string File { get; set; }
        public List<AutoPackage> Packages { get; set; } = new List<AutoPackage>();
        public List<string> Messages { get; set; } = new List<string>();
        public string ToText()
        {
            return NamedPlates + " chapas nomeadas; " + Created + " pranchas geradas; " + Unchanged + " já atualizadas.\n"
                + (UnnamedPlates > 0 ? UnnamedPlates + " chapas sem ITEM não foram incluídas.\n" : "")
                + Packages.Count + " detalhes; sem isométricas; limite de 3 pranchas.\n"
                + string.Join("\n", Packages.Select(p => "ITEM " + p.Item + " | " + p.SheetNumber + " | QTD " + p.Quantity + " | " + p.Status))
                + (Messages.Count > 0 ? "\n" + string.Join("\n", Messages) : "")
                + "\nRelatório: " + File;
        }
    }

    // Um comando: identifica, orienta, isola, cota e distribui os detalhes em até três folhas.
    // Não chama serviços externos. A IA pode executar e revisar o mesmo núcleo pelo MCP.
    public static class AutoDetails
    {
        const double Mm = 304.8;
        const string Engine = "PAG-AUTO-2.2-COMPACTO-SEM-ISO";
        static readonly Guid SchemaId = new Guid("02ED0927-E420-4594-A72F-89E83A080E13");
        static readonly Guid ReportSchemaId = new Guid("7D562376-3C9E-4E58-90B6-649102E6F7AD");
        static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
        static string ProgressFile;
        static void Step(string text)
        {
            if(!string.IsNullOrEmpty(ProgressFile))File.AppendAllText(ProgressFile,DateTime.Now.ToString("HH:mm:ss")+" "+text+Environment.NewLine,Encoding.UTF8);
        }
        static string F(double value) { return value.ToString("0.##", Br); }
        static string Hash(string text) { return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))); }
        static string R(double feet) { return Math.Round(feet * Mm, 1).ToString("0.0", CultureInfo.InvariantCulture); }
        static string Value(Parameter p) { return p == null ? null : p.StorageType == StorageType.String ? p.AsString() : p.AsValueString(); }
        static string Mark(Element e)
        {
            return (Value(e.LookupParameter("MARCA PLACAS CONEX.")) ?? Value(e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)) ?? "").Trim();
        }
        static Schema OwnerSchema()
        {
            var schema = Schema.Lookup(SchemaId);
            if (schema != null) return schema;
            var builder = new SchemaBuilder(SchemaId);
            builder.SetSchemaName("PAG_Detalhamento_Automatico");
            builder.SetReadAccessLevel(AccessLevel.Public); builder.SetWriteAccessLevel(AccessLevel.Public);
            foreach (string field in new[] { "OwnerKey", "Fingerprint", "Kind", "SourceIds" }) builder.AddSimpleField(field, typeof(string));
            return builder.Finish();
        }
        static string Read(Element e, string field)
        {
            var schema = Schema.Lookup(SchemaId); if (schema == null) return null;
            var entity = e.GetEntity(schema); return entity.IsValid() ? entity.Get<string>(schema.GetField(field)) : null;
        }
        static void Tag(Element e, string key, string fingerprint, string kind, IEnumerable<Element> sources)
        {
            var schema = OwnerSchema(); var entity = new Entity(schema);
            entity.Set(schema.GetField("OwnerKey"), key); entity.Set(schema.GetField("Fingerprint"), fingerprint);
            entity.Set(schema.GetField("Kind"), kind); entity.Set(schema.GetField("SourceIds"), string.Join(";", sources.Select(s => s.UniqueId)));
            e.SetEntity(entity);
        }
        static Schema ReportSchema()
        {
            var schema=Schema.Lookup(ReportSchemaId);if(schema!=null)return schema;
            var builder=new SchemaBuilder(ReportSchemaId);builder.SetSchemaName("PAG_Detalhamento_Resultado");
            builder.SetReadAccessLevel(AccessLevel.Public);builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField("ReportJson",typeof(string));return builder.Finish();
        }
        static void StoreReport(ViewSheet sheet,AutoPackage package)
        {
            var schema=ReportSchema();var entity=new Entity(schema);
            entity.Set(schema.GetField("ReportJson"),JsonSerializer.Serialize(package));sheet.SetEntity(entity);
        }
        static AutoPackage StoredReport(ViewSheet sheet)
        {
            var schema=Schema.Lookup(ReportSchemaId);if(schema==null)return null;
            var entity=sheet.GetEntity(schema);if(!entity.IsValid())return null;
            return JsonSerializer.Deserialize<AutoPackage>(entity.Get<string>(schema.GetField("ReportJson")));
        }
        static void Tx(Document doc, string name, Action work)
        {
            var failure = new RollBackFailures();
            using (var tx = new Transaction(doc, name))
            {
                tx.Start(); tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(failure).SetClearAfterRollback(true));
                work();
                if (tx.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Operação revertida: " + string.Join("; ", failure.Messages));
            }
        }
        sealed class EdgeData
        {
            public Edge Edge;
            public Curve Curve;
            public Transform Transform;
            public XYZ A, B;
            public XYZ Mid;
            public XYZ Center, Normal;
            public double Radius, Length;
            public bool Circular;
            public bool Straight, Bound;
            public Reference StartReference, EndReference, CurveReference;
            public List<XYZ> Samples;
        }
        sealed class FaceData
        {
            public Face Face;
            public XYZ Point, Normal;
            public double Area;
            public List<List<EdgeData>> Loops = new List<List<EdgeData>>();
        }
        sealed class CylinderData
        {
            public XYZ Center, Axis;
            public double Radius, Area;
        }
        sealed class GeometryData
        {
            public List<FaceData> Planes = new List<FaceData>();
            public List<CylinderData> Cylinders = new List<CylinderData>();
            public List<XYZ> Points = new List<XYZ>();
            public List<EdgeData> Edges = new List<EdgeData>();
            public double Volume;
            public List<GeometryElement> Roots = new List<GeometryElement>();
        }
        static void Walk(GeometryElement geometry, Transform transform, GeometryData data)
        {
            if (geometry == null) return;
            data.Roots.Add(geometry);
            foreach (GeometryObject obj in geometry)
            {
                if (obj is GeometryInstance instance) { Walk(instance.GetSymbolGeometry(), transform.Multiply(instance.Transform), data); continue; }
                var solid = obj as Solid; if (solid == null || solid.Volume < 1e-10) continue;
                data.Volume += solid.Volume;
                Func<Edge, EdgeData> edge = e => {
                    var curve = e.AsCurve(); var d = new EdgeData { Edge = e, Curve = curve, Transform = transform, Length = curve.Length, Straight = curve is Line, Bound = curve.IsBound };
                    if (curve.IsBound) { d.A = transform.OfPoint(curve.GetEndPoint(0)); d.B = transform.OfPoint(curve.GetEndPoint(1)); }
                    if (curve.IsBound) d.Mid = transform.OfPoint(curve.Evaluate(.5, true));
                    if (curve is Arc arc) { d.Circular = true; d.Center = transform.OfPoint(arc.Center); d.Normal = transform.OfVector(arc.Normal).Normalize(); d.Radius = arc.Radius; }
                    d.Samples=curve.Tessellate().Select(transform.OfPoint).ToList();data.Points.AddRange(d.Samples);
                    return d;
                };
                foreach (Edge e in solid.Edges) data.Edges.Add(edge(e));
                foreach (Face face in solid.Faces)
                {
                    if (face is PlanarFace plane)
                    {
                        var d = new FaceData { Face = plane, Point = transform.OfPoint(plane.Origin), Normal = transform.OfVector(plane.FaceNormal).Normalize(), Area = plane.Area };
                        foreach (EdgeArray loop in face.EdgeLoops) d.Loops.Add(loop.Cast<Edge>().Select(edge).ToList());
                        data.Planes.Add(d);
                    }
                    else if (face is CylindricalFace cylinder)
                        data.Cylinders.Add(new CylinderData { Center = transform.OfPoint(cylinder.Origin), Axis = transform.OfVector(cylinder.Axis).Normalize(), Radius = cylinder.get_Radius(0).GetLength(), Area = cylinder.Area });
                }
            }
        }
        static GeometryData Geometry(Element e, View view)
        {
            var d = new GeometryData();
            Walk(e.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = false }), Transform.Identity, d);
            return d;
        }
        sealed class Part
        {
            public Element Element;
            public string Item, Shape, Fingerprint, Material;
            public GeometryData Geometry;
            public XYZ Center, Normal, Up, Right;
            public double Width, Height, Thickness, OuterRadius, InnerRadius, Eccentricity;
            public bool Shell;
        }
        static Part Analyze(Element e, View readView)
        {
            var geometry = Geometry(e, readView);
            if (geometry.Points.Count == 0 || geometry.Planes.Count == 0) throw new InvalidOperationException("Não foi possível ler as faces da chapa " + e.Id.Value + ".");
            var major = geometry.Planes.OrderByDescending(p => p.Area).First();
            var normal = major.Normal;
            if (normal.Z < -0.001 || (Math.Abs(normal.Z) < 0.001 && (normal.X < -0.001 || Math.Abs(normal.X) < 0.001 && normal.Y < 0))) normal = -normal;
            var parallel = geometry.Planes.Where(p => Math.Abs(p.Normal.DotProduct(normal)) > 0.9999).ToList();
            double thickness = parallel.Max(p => p.Point.DotProduct(normal)) - parallel.Min(p => p.Point.DotProduct(normal));
            var coax = geometry.Cylinders.Where(c => Math.Abs(c.Axis.DotProduct(normal)) > 0.9999).OrderByDescending(c => c.Radius).ToList();
            bool shell = false; double outer = 0, inner = 0, eccentricity = 0;
            if (coax.Count > 1)
            {
                outer = coax.First().Radius;
                var innerFace = coax.FirstOrDefault(c => outer - c.Radius > 0.2 / Mm);
                if (innerFace != null)
                {
                    inner = innerFace.Radius;
                    var delta = innerFace.Center - coax.First().Center;
                    eccentricity = (delta - normal * delta.DotProduct(normal)).GetLength();
                    shell = thickness > 4 * (outer - inner) && outer - inner < outer * 0.1;
                }
            }
            var up = XYZ.BasisZ - normal * normal.DotProduct(XYZ.BasisZ);
            if (up.GetLength() < 0.01) up = XYZ.BasisY - normal * normal.DotProduct(XYZ.BasisY);
            up = up.Normalize();
            if (shell)
            {
                up = normal;
                normal = (XYZ.BasisX - up * up.DotProduct(XYZ.BasisX));
                if (normal.GetLength() < 0.01) normal = XYZ.BasisY - up * up.DotProduct(XYZ.BasisY);
                normal = normal.Normalize();
            }
            var right = up.CrossProduct(normal).Normalize();
            var center = new XYZ((geometry.Points.Min(p => p.X) + geometry.Points.Max(p => p.X)) / 2,
                (geometry.Points.Min(p => p.Y) + geometry.Points.Max(p => p.Y)) / 2, (geometry.Points.Min(p => p.Z) + geometry.Points.Max(p => p.Z)) / 2);
            double width = geometry.Points.Max(p => p.DotProduct(right)) - geometry.Points.Min(p => p.DotProduct(right));
            double height = geometry.Points.Max(p => p.DotProduct(up)) - geometry.Points.Min(p => p.DotProduct(up));
            var shape = Hash(string.Join("|", geometry.Edges.Select(d => R(d.Length) + (d.Circular ? "R" + R(d.Radius) : "L")).OrderBy(s => s))
                + "|" + string.Join("|", geometry.Planes.Select(p => Math.Round(p.Area * Mm * Mm / 10) * 10).OrderBy(a => a)));
            string material = Value(e.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)) ?? "NÃO INFORMADO";
            return new Part { Element = e, Item = Mark(e), Shape = shape, Geometry = geometry, Normal = normal, Up = up, Right = right,
                Center = center, Width = width, Height = height, Thickness = shell ? outer - inner : thickness,
                Shell = shell, OuterRadius = outer, InnerRadius = inner, Eccentricity = eccentricity, Material = material,
                Fingerprint = Hash(Engine + "|" + shape + "|" + material + "|" + Value(e.LookupParameter("Tipo de chapa")) + "|" + e.UniqueId + "|" + center.ToString()) };
        }
        static int Scale(double width, double height, double paperWidth, double paperHeight)
        {
            double need = Math.Max(width * Mm / Math.Max(20, paperWidth - 45), height * Mm / Math.Max(20, paperHeight - 45));
            return new[] { 1,2,5,10,15,20,25,50,75,100,150,200,250,500 }.FirstOrDefault(s => s >= need) is int result && result > 0 ? result : 500;
        }
        static string Clean(string name)
        {
            foreach (char c in new[] { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~', '/' }) name = name.Replace(c, '-');
            return name.Length > 70 ? name.Substring(0,70) : name;
        }
        static void CommonView(View view, string name, int scale)
        {
            view.ViewTemplateId = ElementId.InvalidElementId; view.Name = name; view.Scale = scale;
            view.DetailLevel = ViewDetailLevel.Fine; view.DisplayStyle = DisplayStyle.HLR;
            var annotation = view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
            if (annotation != null && !annotation.IsReadOnly) annotation.Set(0);
            foreach (var category in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Viewers, BuiltInCategory.OST_Elev })
            {
                var id = new ElementId(category); if (view.CanCategoryBeHidden(id)) view.SetCategoryHidden(id, true);
            }
        }
        static ViewSection Detail(Document doc, Part part, XYZ normal, XYZ up, string name, int scale, ElementId type)
        {
            normal = normal.Normalize(); up = (up - normal * up.DotProduct(normal)).Normalize();
            var x = up.CrossProduct(normal).Normalize();
            double minZ = part.Geometry.Points.Min(p => (p - part.Center).DotProduct(normal));
            double maxZ = part.Geometry.Points.Max(p => (p - part.Center).DotProduct(normal));
            var transform = Transform.Identity; transform.BasisX = x; transform.BasisY = up; transform.BasisZ = normal;
            transform.Origin = part.Center + normal * (minZ - 5 / Mm);
            var inverse = transform.Inverse; var points = part.Geometry.Points.Select(inverse.OfPoint).ToList();
            double margin = 12 * scale / Mm;
            var box = new BoundingBoxXYZ { Transform = transform,
                Min = new XYZ(points.Min(p => p.X) - margin, points.Min(p => p.Y) - margin, 0),
                Max = new XYZ(points.Max(p => p.X) + margin, points.Max(p => p.Y) + margin, maxZ - minZ + 10 / Mm) };
            var view = ViewSection.CreateDetail(doc, type, box);
            CommonView(view, name, scale); doc.Regenerate();
            view.IsolateElementsTemporary(new List<ElementId> { part.Element.Id }); view.ConvertTemporaryHideIsolateToPermanent();
            view.CropBoxVisible = false;
            return view;
        }
        static View3D Isometric(Document doc, Part part, string name, int scale, ElementId type)
        {
            var view = View3D.CreateIsometric(doc, type); CommonView(view, name, scale);
            var towardEye = (part.Normal + part.Right * 0.65 + part.Up * 0.55).Normalize();
            var forward = -towardEye; var up = (part.Up - forward * part.Up.DotProduct(forward)).Normalize();
            var eye = part.Center + towardEye * Math.Max(part.Width,part.Height) * 3;
            view.SetOrientation(new ViewOrientation3D(eye, up, forward)); view.SaveOrientationAndLock();
            double gap = 5 / Mm;
            view.SetSectionBox(new BoundingBoxXYZ { Min = new XYZ(part.Geometry.Points.Min(p => p.X)-gap, part.Geometry.Points.Min(p => p.Y)-gap, part.Geometry.Points.Min(p => p.Z)-gap),
                Max = new XYZ(part.Geometry.Points.Max(p => p.X)+gap, part.Geometry.Points.Max(p => p.Y)+gap, part.Geometry.Points.Max(p => p.Z)+gap) });
            view.IsSectionBoxActive = true; doc.Regenerate();
            view.IsolateElementsTemporary(new List<ElementId> { part.Element.Id }); view.ConvertTemporaryHideIsolateToPermanent();
            return view;
        }
        static ViewDrafting IsometricProjection(Document doc,Part part,string name,int scale)
        {
            var type=new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t=>t.ViewFamily==ViewFamily.Drafting);
            var view=ViewDrafting.Create(doc,type.Id);view.Name=name;view.Scale=scale;
            var forward=-(part.Normal+part.Right*.65+part.Up*.55).Normalize();
            var up=(part.Up-forward*part.Up.DotProduct(forward)).Normalize();var right=forward.CrossProduct(up).Normalize();
            Func<XYZ,XYZ> project=p=>new XYZ((p-part.Center).DotProduct(right),(p-part.Center).DotProduct(up),0);
            var segments=new HashSet<string>();
            foreach(var edge in part.Geometry.Edges)
            {
                var points=edge.Samples.Select(project).ToList();
                for(int i=1;i<points.Count;i++)
                {
                    var a=points[i-1];var b=points[i];if(a.DistanceTo(b)<doc.Application.ShortCurveTolerance)continue;
                    string sa=a.ToString(),sb=b.ToString(),key=string.CompareOrdinal(sa,sb)<0?sa+sb:sb+sa;
                    if(segments.Add(key))doc.Create.NewDetailCurve(view,Line.CreateBound(a,b));
                }
            }
            return view;
        }
        sealed class Hole
        {
            public XYZ Center; public double Radius; public string Label; public double X, Y;
        }
        static List<Hole> Holes(FaceData face)
        {
            var circles = new List<Hole>();
            var outerLoop = face.Loops.OrderByDescending(l => l.Sum(e => e.Length)).FirstOrDefault();
            foreach (var loop in face.Loops)
            {
                if (ReferenceEquals(loop, outerLoop)) continue;
                if (loop.Count == 0 || loop.Any(e => !e.Circular)) continue;
                var first = loop[0];
                if (loop.Any(e => Math.Abs(e.Radius-first.Radius)>0.05/Mm || e.Center.DistanceTo(first.Center)>0.05/Mm)) continue;
                if (Math.Abs(loop.Sum(e => e.Length) - 2*Math.PI*first.Radius)>0.2/Mm) continue;
                circles.Add(new Hole { Center = first.Center, Radius = first.Radius });
            }
            return circles;
        }
        static ElementId TextType(Document doc, string preferred, double mm)
        {
            var types = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            var own = types.FirstOrDefault(t => t.Name == preferred); if (own != null) return own.Id;
            var type = (TextNoteType)types.First().Duplicate(preferred); type.get_Parameter(BuiltInParameter.TEXT_SIZE).Set(mm/Mm);
            type.get_Parameter(BuiltInParameter.TEXT_FONT)?.Set("Arial"); return type.Id;
        }
        static TextNote Text(Document doc, View view, XYZ position, string content, ElementId type, double widthMm=0)
        {
            var options = new TextNoteOptions(type) { HorizontalAlignment = HorizontalTextAlignment.Left };
            return widthMm > 0 ? TextNote.Create(doc,view.Id,position,widthMm/Mm,content,options) : TextNote.Create(doc,view.Id,position,content,options);
        }
        static DimensionType PreciseType(Document doc, DimensionType basis)
        {
            bool angular=basis.StyleType==DimensionStyleType.Angular;
            string name="PAG Auto - "+basis.StyleType+" - 0,1 "+(angular?"grau":"mm");
            var existing=new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().FirstOrDefault(t=>t.Name==name);
            if(existing!=null)return existing;
            var type=(DimensionType)basis.Duplicate(name);
            var options=new FormatOptions(angular?UnitTypeId.Degrees:UnitTypeId.Millimeters) {UseDefault=false,Accuracy=.1,SuppressTrailingZeros=true};
            type.SetUnitsFormatOptions(options);return type;
        }
        static bool Linear(Document doc, View view, Reference first, Reference second, XYZ start, XYZ direction, double expected, DimensionType type, AutoPackage package)
        {
            if (first==null || second==null || expected<0.1/Mm) return false;
            using (var sub = new SubTransaction(doc))
            {
                sub.Start();
                try
                {
                    var refs = new ReferenceArray(); refs.Append(first); refs.Append(second);
                    var dim = doc.Create.NewDimension(view,Line.CreateBound(start,start+direction*expected),refs,type);
                    doc.Regenerate();
                    if (dim==null || !dim.Value.HasValue || dim.Value<=0 || Math.Abs(dim.Value.Value-expected)>0.15/Mm) { sub.RollBack(); return false; }
                    sub.Commit(); package.ExpectedDimensions[dim.Id.Value]=expected; return true;
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { sub.RollBack(); return false; }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { sub.RollBack(); return false; }
            }
        }
        // Nunca usar Edge.GetEndPointReference nas chapas nativas de aço: essa chamada
        // causou AccessViolation no Revit 2025.5 (registro Windows 19/10/2026 16:30:58).
        // As referências de pontos/arcos abaixo pertencem a DetailCurves do contorno extraído.
        static List<EdgeData> Trace(Document doc, View view, GeometryData geometry)
        {
            var origin=view.Origin;var normal=view.ViewDirection;var right=view.RightDirection;var up=view.UpDirection;
            Func<XYZ,XYZ> project=p=>origin+right*(p-origin).DotProduct(right)+up*(p-origin).DotProduct(up);
            var face=geometry.Planes.Where(f=>Math.Abs(f.Normal.DotProduct(normal))>.9999).OrderByDescending(f=>f.Area).FirstOrDefault();
            var sources=face!=null?face.Loops.SelectMany(l=>l).ToList():geometry.Edges;
            // Copiar todos os valores geométricos antes da primeira modificação/regeneração.
            var values=sources.Select(e=>new EdgeData{A=e.A==null?null:project(e.A),B=e.B==null?null:project(e.B),Mid=e.Mid==null?null:project(e.Mid),
                Center=e.Center==null?null:project(e.Center),Normal=e.Normal,Radius=e.Radius,Length=e.Length,Circular=e.Circular,Straight=e.Straight,Bound=e.Bound}).ToList();
            var result=new List<EdgeData>();var keys=new HashSet<string>();
            foreach(var e in values)
            {
                Curve curve=null;
                if(e.Straight && e.A!=null && e.A.DistanceTo(e.B)>doc.Application.ShortCurveTolerance)curve=Line.CreateBound(e.A,e.B);
                else if(e.Circular && Math.Abs(e.Normal.DotProduct(normal))>.9999)
                {
                    if(e.Bound && e.A.DistanceTo(e.B)>doc.Application.ShortCurveTolerance && e.Mid!=null)curve=Arc.Create(e.A,e.B,e.Mid);
                    else curve=Arc.Create(e.Center,e.Radius,0,2*Math.PI,right,up);
                }
                if(curve==null)continue;
                string a=e.A?.ToString()??e.Center.ToString(),b=e.B?.ToString()??a;
                string key=(string.CompareOrdinal(a,b)<0?a+"|"+b:b+"|"+a)+(e.Circular?"R"+R(e.Radius):"L");
                if(!keys.Add(key))continue;
                var detail=doc.Create.NewDetailCurve(view,curve);doc.Regenerate();
                var actual=detail.GeometryCurve;e.CurveReference=actual.Reference;
                if(actual.IsBound){e.StartReference=actual.GetEndPointReference(0);e.EndReference=actual.GetEndPointReference(1);}
                result.Add(e);
            }
            return result;
        }
        static int Dimensions(Document doc, View view, Part part, AutoPackage package, bool contour, ElementId textType)
        {
            var type = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(t => t.StyleType==DimensionStyleType.Linear)
                .OrderByDescending(t => t.Name=="Linear com centro - 2mm").ThenBy(t => t.Name).First();
            type=PreciseType(doc,type);
            int count=0; var origin=view.Origin; var right=view.RightDirection; var up=view.UpDirection;
            var points=part.Geometry.Points;
            double minX=points.Min(p => (p-origin).DotProduct(right)), minY=points.Min(p => (p-origin).DotProduct(up));
            double maxX=points.Max(p => (p-origin).DotProduct(right)), maxY=points.Max(p => (p-origin).DotProduct(up));
            double gap=8*view.Scale/Mm;
            var done=new HashSet<string>();
            var traces=Trace(doc,view,part.Geometry);
            foreach (var axis in new[] { right,up })
            {
                var start=origin+right*(minX-gap)+up*(minY-gap);
                double expected=axis==right?maxX-minX:maxY-minY;
                if(expected<.1/Mm)continue;
                // Duas linhas-testemunha paralelas mantêm a direção ortogonal da cota.
                // Referências a vértices de cantos opostos podem ser realinhadas à diagonal
                // pelo Revit no Commit, mesmo se o valor provisório parece correto.
                var tangent=axis==right?up:right;
                var basePoint=origin+right*(axis==right?minX:minX-gap*.2)+up*(axis==right?minY-gap*.2:minY);
                double witness=2*view.Scale/Mm;
                var first=doc.Create.NewDetailCurve(view,Line.CreateBound(basePoint-tangent*witness,basePoint+tangent*witness));
                var lastPoint=basePoint+axis*expected;
                var last=doc.Create.NewDetailCurve(view,Line.CreateBound(lastPoint-tangent*witness,lastPoint+tangent*witness));doc.Regenerate();
                bool made=Linear(doc,view,first.GeometryCurve.Reference,last.GeometryCurve.Reference,start,axis,expected,type,package);
                if(made)package.ExtractedContourDimensions++;
                if(made){count++;done.Add(axis==right?"X":"Y");}
            }
            if(!contour)return count;
            var geometry=part.Geometry;
            var face=geometry.Planes.Where(f => Math.Abs(f.Normal.DotProduct(view.ViewDirection))>.9999).OrderByDescending(f => f.Area).FirstOrDefault();
            if(face==null){package.Review.Add("Vista principal sem face plana de contorno; verificar recortes da peça curva.");return count;}
            var circles=traces.Where(e=>e.Circular && e.CurveReference!=null)
                .GroupBy(e=>R(e.Radius)).OrderByDescending(g=>g.First().Radius).Select(g=>g.First()).Take(12).ToList();
            foreach(var arc in circles)
            {
                using(var sub=new SubTransaction(doc))
                {
                    sub.Start();
                    try
                    {
                        bool diameter=face.Loops.Any(l=>l.All(e=>e.Circular) && l.All(e=>Math.Abs(e.Radius-arc.Radius)<.05/Mm) && Math.Abs(l.Sum(e=>e.Length)-2*Math.PI*arc.Radius)<.2/Mm);
                        var dim=RadialDimension.Create(doc,view,arc.CurveReference,diameter);
                        dim.ChangeTypeId(PreciseType(doc,(DimensionType)doc.GetElement(dim.GetTypeId())).Id);doc.Regenerate();
                        double expected=arc.Radius*(diameter?2:1);
                        if(dim==null || !dim.Value.HasValue || Math.Abs(dim.Value.Value-expected)>.15/Mm){sub.RollBack();continue;}
                        var hit=arc.Mid??arc.Center+right*arc.Radius;
                        var radial=(hit-arc.Center).Normalize();
                        var desired=diameter?arc.Center+right*(arc.Radius+6*view.Scale/Mm)+up*(3*view.Scale/Mm)
                            :hit+radial*(6*view.Scale/Mm)+view.ViewDirection.CrossProduct(radial)*(3*view.Scale/Mm);
                        if(dim.IsTextPositionAdjustable())dim.LeaderEndPosition=hit;
                        if(dim.IsTextPositionAdjustable())dim.TextPosition=origin+right*(desired-origin).DotProduct(right)+up*(desired-origin).DotProduct(up);
                        doc.Regenerate();sub.Commit();count++;package.ExtractedContourDimensions++;package.ExpectedDimensions[dim.Id.Value]=expected;
                    }
                    catch(Autodesk.Revit.Exceptions.ArgumentException){sub.RollBack();package.Review.Add("Raio/diâmetro R"+F(arc.Radius*Mm)+" sem referência radial aceita.");}
                    catch(Autodesk.Revit.Exceptions.InvalidOperationException){sub.RollBack();package.Review.Add("Raio/diâmetro R"+F(arc.Radius*Mm)+" não cotado automaticamente.");}
                }
            }
            // Cotar os segmentos retos que não são redundantes com as cotas gerais.
            var outer=traces.Where(e=>e.Straight).ToList();
            if(outer.Count<=16)
                for(int index=0;index<outer.Count;index++)
                {
                    var edge=outer[index];if(edge.Length<15/Mm)continue;
                    var direction=(edge.B-edge.A).Normalize();
                    if(Math.Abs(direction.DotProduct(right))>.9999 && done.Contains("X") || Math.Abs(direction.DotProduct(up))>.9999 && done.Contains("Y"))continue;
                    var mid=(edge.A+edge.B)/2;var away=mid-part.Center;away-=view.ViewDirection*away.DotProduct(view.ViewDirection);
                    var perpendicular=view.ViewDirection.CrossProduct(direction).Normalize();if(perpendicular.DotProduct(away)<0)perpendicular=-perpendicular;
                    var start=edge.A+perpendicular*gap;start-=view.ViewDirection*(start-origin).DotProduct(view.ViewDirection);
                    if(Linear(doc,view,edge.StartReference,edge.EndReference,start,direction,edge.Length,type,package)){count++;package.ExtractedContourDimensions++;}
                }
            var angleType=new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .Where(t=>t.StyleType==DimensionStyleType.Angular).OrderByDescending(t=>t.Name.Contains("2mm")).FirstOrDefault();
            if(angleType!=null)angleType=PreciseType(doc,angleType);
            var measuredAngles=new HashSet<string>();
            if(angleType!=null && outer.Count<=16)
                for(int i=0;i<outer.Count;i++)for(int j=i+1;j<outer.Count;j++)
                {
                    var a=outer[i];var b=outer[j];XYZ vertex=null,da=null,db=null;
                    if(a.A.DistanceTo(b.A)<.05/Mm){vertex=a.A;da=a.B-a.A;db=b.B-b.A;}
                    else if(a.A.DistanceTo(b.B)<.05/Mm){vertex=a.A;da=a.B-a.A;db=b.A-b.B;}
                    else if(a.B.DistanceTo(b.A)<.05/Mm){vertex=a.B;da=a.A-a.B;db=b.B-b.A;}
                    else if(a.B.DistanceTo(b.B)<.05/Mm){vertex=a.B;da=a.A-a.B;db=b.A-b.B;}
                    if(vertex==null)continue;da=da.Normalize();db=db.Normalize();double angle=Math.Acos(Math.Max(-1,Math.Min(1,da.DotProduct(db))));
                    if(angle<.01 || angle>Math.PI-.01 || Math.Abs(angle-Math.PI/2)<.001)continue;
                    string angleKey=Math.Round(angle*180/Math.PI,1).ToString(CultureInfo.InvariantCulture);
                    if(!measuredAngles.Add(angleKey))continue;
                    var ay=view.ViewDirection.CrossProduct(da).Normalize();if(ay.DotProduct(db)<0)ay=-ay;
                    double radius=Math.Min(Math.Min(a.Length,b.Length)*.35,12*view.Scale/Mm);
                    using(var sub=new SubTransaction(doc))
                    {
                        sub.Start();
                        try
                        {
                            var arc=Arc.Create(vertex,radius,0,angle,da,ay);
                            var dimension=AngularDimension.Create(doc,view,arc,new List<Reference>{a.CurveReference,b.CurveReference},angleType);doc.Regenerate();
                            if(dimension==null || !dimension.Value.HasValue || Math.Abs(dimension.Value.Value-angle)>.0001){sub.RollBack();continue;}
                            sub.Commit();count++;package.ExtractedContourDimensions++;package.ExpectedDimensions[dimension.Id.Value]=angle;package.AngularDimensions.Add(dimension.Id.Value);
                        }
                        catch(Autodesk.Revit.Exceptions.ArgumentException){sub.RollBack();package.Review.Add("Ângulo "+F(angle*180/Math.PI)+"° sem cota angular aceita.");}
                        catch(Autodesk.Revit.Exceptions.InvalidOperationException){sub.RollBack();package.Review.Add("Ângulo "+F(angle*180/Math.PI)+"° não cotado automaticamente.");}
                    }
                }
            return count;
        }
        static List<Hole> AnnotateHoles(Document doc, View view, Part part, ElementId textType)
        {
            if(part.Shell)return new List<Hole>();
            var geometry=part.Geometry;
            var face=geometry.Planes.Where(f=>Math.Abs(f.Normal.DotProduct(view.ViewDirection))>.9999).OrderByDescending(f=>f.Area).FirstOrDefault();
            if(face==null)return new List<Hole>();var holes=Holes(face);
            var right=view.RightDirection;var up=view.UpDirection;var origin=view.Origin;
            double minX=geometry.Points.Min(p=>(p-origin).DotProduct(right)),minY=geometry.Points.Min(p=>(p-origin).DotProduct(up));
            holes=holes.OrderBy(h=>Math.Round(h.Center.DotProduct(up)*Mm,1)).ThenBy(h=>h.Center.DotProduct(right)).ToList();
            for(int i=0;i<holes.Count;i++)
            {
                var h=holes[i];h.Label="H"+(i+1).ToString("00");h.X=((h.Center-origin).DotProduct(right)-minX)*Mm;h.Y=((h.Center-origin).DotProduct(up)-minY)*Mm;
                var center=origin+right*(h.Center-origin).DotProduct(right)+up*(h.Center-origin).DotProduct(up);
                double cross=Math.Min(h.Radius*.5,view.Scale*1.5/Mm);
                doc.Create.NewDetailCurve(view,Line.CreateBound(center-right*cross,center+right*cross));
                doc.Create.NewDetailCurve(view,Line.CreateBound(center-up*cross,center+up*cross));
                Text(doc,view,center+right*(h.Radius+view.Scale/Mm)+up*(view.Scale/Mm),h.Label,textType);
            }
            if(holes.Count>0)
            {
                var datum=origin+right*minX+up*minY;double len=12*view.Scale/Mm;
                doc.Create.NewDetailCurve(view,Line.CreateBound(datum,datum+right*len));
                doc.Create.NewDetailCurve(view,Line.CreateBound(datum,datum+up*len));
                Text(doc,view,datum-right*view.Scale*3/Mm-up*view.Scale*2/Mm,"0",textType);
            }
            return holes;
        }
        sealed class Cell { public double X,Y,W,H; }
        static Viewport Place(Document doc, ViewSheet sheet, View view, Cell cell, ElementId viewportType, string title, bool allowMissing=false)
        {
            view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(title);
            var viewport=Viewport.Create(doc,sheet.Id,view.Id,new XYZ(cell.X,cell.Y,0));
            if(viewport==null){if(allowMissing)return null;throw new InvalidOperationException("O Revit não criou a janela da vista "+view.Name+".");}
            if(viewportType!=ElementId.InvalidElementId)viewport.ChangeTypeId(viewportType);
            doc.Regenerate();
            for(int attempt=0;attempt<8;attempt++)
            {
                var bounds=viewport.GetBoxOutline();
                if(bounds==null)throw new InvalidOperationException("Vista sem limites de impressão: "+view.Name);
                double w=bounds.MaximumPoint.X-bounds.MinimumPoint.X,h=bounds.MaximumPoint.Y-bounds.MinimumPoint.Y;
                double factor=Math.Max(w/(cell.W/Mm),h/(cell.H/Mm));if(factor<=1.01)break;
                int need=(int)Math.Ceiling(view.Scale*factor*1.05); view.Scale=new[]{1,2,5,10,15,20,25,50,75,100,150,200,250,500,1000}.FirstOrDefault(s=>s>=need) is int chosen && chosen>0?chosen:1000;doc.Regenerate();
            }
            viewport.SetBoxCenter(new XYZ(cell.X,cell.Y,0));doc.Regenerate();
            var box=viewport.GetBoxOutline();
            if(box==null)throw new InvalidOperationException("Vista sem limites após posicionar: "+view.Name);
            viewport.LabelOffset=new XYZ(0,-8/Mm,0);viewport.LabelLineLength=Math.Min(cell.W/Mm,Math.Max(40/Mm,box.MaximumPoint.X-box.MinimumPoint.X));
            return viewport;
        }
        sealed class Plan
        {
            public List<Part> Parts; public int Variant, Span=1, Page, Column, Row;
            public bool Duplicate; public string Key, Fingerprint;
        }
        sealed class Panel { public double Left,Top,W,H; }
        static int CompactScale(double width,double height,double paperWidth,double paperHeight)
        {
            double need=Math.Max(width*Mm/Math.Max(20,paperWidth-24),height*Mm/Math.Max(20,paperHeight-24));
            return new[]{5,10,15,20,25,50,75,100,150,200,250,500,1000}.FirstOrDefault(s=>s>=need) is int result && result>0?result:1000;
        }
        static AutoPackage CreateCompactPackage(Document doc,Plan plan,ViewSheet sheet,Panel panel,
            ElementId detailType,ElementId viewportType)
        {
            var parts=plan.Parts;var part=parts.First();var sources=parts.Select(p=>p.Element).ToList();
            var package=new AutoPackage{Item=part.Item,Quantity=parts.Count,SourceIds=sources.Select(e=>e.Id.Value).ToList(),
                SheetId=sheet.Id.Value,SheetNumber=sheet.SheetNumber};
            string suffix=plan.Duplicate?" - V"+plan.Variant:"";
            if(plan.Duplicate)package.Review.Add("Mesmo ITEM em geometrias diferentes; variante "+plan.Variant+".");
            var text=TextType(doc,"PAG Auto - 2mm",2);
            var small=TextType(doc,"PAG Auto - 1,8mm",1.8);
            var heading=TextType(doc,"PAG Auto - 2,5mm",2.5);
            double left=panel.Left,top=panel.Top,bottom=top-panel.H;
            doc.Create.NewDetailCurve(sheet,Line.CreateBound(new XYZ(left/Mm,top/Mm,0),new XYZ((left+panel.W)/Mm,top/Mm,0)));
            Text(doc,sheet,new XYZ((left+4)/Mm,(top-4)/Mm,0),
                "ITEM "+part.Item+suffix+"   |   QTD "+parts.Count+"   |   "+part.Material+"   |   e = "+F(part.Thickness*Mm)+" mm",
                heading,panel.W-10);
            bool manyHoles=plan.Span>1;
            double drawingTop=top-18,drawingBottom=bottom+37,drawingHeight=drawingTop-drawingBottom;
            Cell frontCell,sideCell;
            if(manyHoles)
            {
                frontCell=new Cell{X=(left+panel.W*.28)/Mm,Y=(drawingTop+drawingBottom)/2/Mm,
                    W=panel.W*.53-12,H=drawingHeight-12};
                sideCell=new Cell{X=(left+panel.W*.76)/Mm,Y=(drawingTop-35)/Mm,W=panel.W*.43-12,H=55};
            }
            else
            {
                frontCell=new Cell{X=(left+panel.W*.37)/Mm,Y=(drawingTop+drawingBottom)/2/Mm,
                    W=panel.W*.69-12,H=drawingHeight-20};
                sideCell=new Cell{X=(left+panel.W*.87)/Mm,Y=(drawingTop+drawingBottom)/2/Mm,
                    W=panel.W*.22-10,H=drawingHeight-20};
            }
            string prefix="PAG AUTO - ITEM "+Clean(part.Item)+suffix+" - "+part.Element.Id.Value;
            var front=Detail(doc,part,part.Normal,part.Up,prefix+" - PRINCIPAL",
                CompactScale(part.Width,part.Height,frontCell.W,frontCell.H),detailType);
            Tag(front,plan.Key,plan.Fingerprint,"front",sources);package.ViewIds.Add(front.Id.Value);doc.Regenerate();
            package.Dimensions+=Dimensions(doc,front,part,package,true,text);
            var holes=AnnotateHoles(doc,front,part,small);package.HoleCount=holes.Count;
            if(!part.Shell&&part.Element.CanBeHidden(front))front.HideElements(new List<ElementId>{part.Element.Id});
            var sideNormal=part.Shell?part.Up:part.Right;var sideUp=part.Shell?part.Normal:part.Up;
            double sideW=part.Shell?part.Width:part.Thickness;
            var side=Detail(doc,part,sideNormal,sideUp,prefix+" - SECUNDÁRIA",
                CompactScale(sideW,part.Shell?part.Width:part.Height,sideCell.W,sideCell.H),detailType);
            Tag(side,plan.Key,plan.Fingerprint,"side",sources);package.ViewIds.Add(side.Id.Value);doc.Regenerate();
            package.Dimensions+=Dimensions(doc,side,part,package,false,text);
            Place(doc,sheet,front,frontCell,viewportType,"ITEM "+part.Item+suffix+" - PRINCIPAL");
            Place(doc,sheet,side,sideCell,viewportType,part.Shell?"EXTREMIDADE":"LATERAL");
            if(part.Shell)
            {
                package.Review.Add("Calandrada: desenvolvimento/recortes pendentes.");
                if(part.Eccentricity>.1/Mm)package.Review.Add("Eixos cilíndricos afastados "+F(part.Eccentricity*Mm)+" mm.");
            }
            string description=Value(part.Element.LookupParameter("Tipo de chapa"))??"";
            if(description.Contains("304")&&part.Material.Contains("316"))package.Review.Add("Descrição AISI 304; modelo AISI 316.");
            if(description.Contains("1/8")&&Math.Abs(part.Thickness*Mm-3.175)>.2)package.Review.Add("Descrição 1/8 pol.; geometria "+F(part.Thickness*Mm)+" mm.");
            if(package.Dimensions==0)package.Review.Add("Sem cotas válidas.");
            if(holes.Count>0)
            {
                double tableLeft=manyHoles?left+panel.W*.55:left+5;
                double tableTop=manyHoles?drawingTop-82:bottom+29;
                double tableWidth=manyHoles?panel.W*.43:panel.W-10;
                int columns=manyHoles?3:Math.Min(3,holes.Count),rows=(int)Math.Ceiling(holes.Count/(double)columns);
                Text(doc,sheet,new XYZ(tableLeft/Mm,(tableTop+6)/Mm,0),"FUROS: X / Y EM mm; ORIGEM 0 NA PRINCIPAL",small,tableWidth);
                for(int c=0;c<columns;c++)
                {
                    double x=tableLeft+c*tableWidth/columns;
                    Text(doc,sheet,new XYZ(x/Mm,tableTop/Mm,0),"FURO     X         Y         Ø",small);
                    for(int row=0;row<rows;row++)
                    {
                        int index=c*rows+row;if(index>=holes.Count)break;var h=holes[index];
                        Text(doc,sheet,new XYZ(x/Mm,(tableTop-(row+1)*3.4)/Mm,0),
                            h.Label+"   "+F(h.X)+"   "+F(h.Y)+"   "+F(h.Radius*Mm*2),small);
                    }
                }
                if(manyHoles&&tableTop-(rows+1)*3.4<bottom+22)
                    throw new InvalidOperationException("Tabela de furos excedeu o espaço reservado ao ITEM "+part.Item+".");
            }
            package.Status=package.Review.Count==0?"GERADO":"GERADO — REVISAR";
            if(package.Review.Count>0)
                Text(doc,sheet,new XYZ((left+5)/Mm,(bottom+14)/Mm,0),string.Join("  ",package.Review.Distinct()),small,panel.W-12);
            Step("ITEM "+part.Item+suffix+": "+sheet.SheetNumber+"; "+package.Dimensions+" cotas; "+holes.Count+" furos; sem isométrica");
            return package;
        }
        public static AutoReport Generate(Document doc,long[] onlyElementIds=null,bool force=false)
        {
            if(doc==null||doc.IsFamilyDocument||string.IsNullOrEmpty(doc.PathName))throw new InvalidOperationException("Abra e salve o projeto antes de gerar.");
            bool full=onlyElementIds==null||onlyElementIds.Length==0;
            var all=new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructConnectionPlates).WhereElementIsNotElementType().ToList();
            if(!full){var requested=new HashSet<long>(onlyElementIds);all=all.Where(e=>requested.Contains(e.Id.Value)).ToList();}
            var report=new AutoReport{Document=doc.Title,UnnamedPlates=all.Count(e=>string.IsNullOrEmpty(Mark(e))),NamedPlates=all.Count(e=>!string.IsNullOrEmpty(Mark(e)))};
            if(report.NamedPlates==0){report.Messages.Add("Preencha MARCA PLACAS CONEX. nas chapas.");return report;}
            if(report.NamedPlates>200)throw new InvalidOperationException("Este lote aceita até 200 chapas nomeadas.");
            var readView=new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .Where(v=>!v.IsTemplate&&!v.Name.StartsWith("PAG AUTO")).OrderByDescending(v=>v.DetailLevel==ViewDetailLevel.Fine).FirstOrDefault();
            if(readView==null)throw new InvalidOperationException("É necessária uma vista 3D para leitura da geometria.");
            var titleBlock=new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()
                .GroupBy(e=>e.GetTypeId()).OrderByDescending(g=>g.Count()).Select(g=>doc.GetElement(g.Key)).OfType<FamilySymbol>().FirstOrDefault();
            if(titleBlock==null)throw new InvalidOperationException("Coloque o carimbo padrão em uma folha.");
            var detailType=new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t=>t.ViewFamily==ViewFamily.Detail).Id;
            var viewportType=new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>().Select(v=>doc.GetElement(v.GetTypeId()))
                .FirstOrDefault(t=>t.Name.Contains("Título+Escala"))?.Id??ElementId.InvalidElementId;
            var analyzed=all.Where(e=>!string.IsNullOrEmpty(Mark(e))).Select(e=>Analyze(e,readView)).ToList();
            var plans=new List<Plan>();
            foreach(var item in analyzed.GroupBy(p=>p.Item).OrderBy(g=>g.Key,StringComparer.OrdinalIgnoreCase))
            {
                var variants=item.GroupBy(p=>p.Shape).OrderBy(g=>g.Min(p=>p.Element.Id.Value)).ToList();int variant=0;
                foreach(var geometry in variants)
                {
                    var parts=geometry.OrderBy(p=>p.Element.Id.Value).ToList();var part=parts.First();variant++;
                    plans.Add(new Plan{Parts=parts,Variant=variant,Duplicate=variants.Count>1,
                        Span=!part.Shell&&Holes(part.Geometry.Planes.OrderByDescending(f=>f.Area).First()).Count>18?2:1,
                        Key="ITEM:"+part.Item+":REP:"+part.Element.UniqueId,
                        Fingerprint=Hash(string.Join("|",parts.Select(p=>p.Fingerprint))+"|"+parts.Count+"|"+variants.Count)});
                }
            }
            string scope=full?"COMPACT:ALL":"COMPACT:"+Hash(string.Join("|",all.Select(e=>e.UniqueId).OrderBy(s=>s)));
            string fingerprint=Hash(Engine+"|"+string.Join("|",plans.Select(p=>p.Fingerprint)));
            int rows=Math.Max(1,(int)Math.Ceiling(plans.Sum(p=>p.Span)/9.0)),pageCount;
            while(true)
            {
                int slot=0,capacity=rows*3;
                foreach(var plan in plans)
                {
                    if(plan.Span==2&&slot%3==2)slot++;
                    if(slot%capacity+plan.Span>capacity)slot+=capacity-slot%capacity;
                    plan.Page=slot/capacity;plan.Row=slot%capacity/3;plan.Column=slot%3;slot+=plan.Span;
                }
                pageCount=plans.Max(p=>p.Page)+1;if(pageCount<=3)break;rows++;
            }
            string folder=Path.Combine(Path.GetDirectoryName(doc.PathName),"APOIO DETALHAMENTO","AUTO");Directory.CreateDirectory(folder);
            report.File=Path.Combine(folder,"ultima-geracao.json");ProgressFile=Path.Combine(folder,"progresso-geracao.log");
            Step("INÍCIO COMPACTO: "+plans.Count+" detalhes em "+pageCount+" folhas; sem isométricas");
            var ownedSheets=new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(s=>Read(s,"OwnerKey")==scope||full&&(Read(s,"OwnerKey")??"").StartsWith("ITEM:")).ToList();
            if(!force&&ownedSheets.Count==pageCount&&ownedSheets.All(s=>Read(s,"OwnerKey")==scope&&Read(s,"Fingerprint")==fingerprint))
            {
                var schema=ReportSchema();var entity=ownedSheets.First().GetEntity(schema);
                if(entity.IsValid())
                {
                    var previous=JsonSerializer.Deserialize<AutoReport>(entity.Get<string>(schema.GetField("ReportJson")));
                    if(previous!=null&&previous.Packages.Count==plans.Count&&previous.Packages.All(p=>p.ViewIds.All(id=>doc.GetElement(new ElementId(id))!=null)))
                    {
                        previous.Created=0;previous.Unchanged=pageCount;previous.File=report.File;
                        File.WriteAllText(report.File,JsonSerializer.Serialize(previous,new JsonSerializerOptions{WriteIndented=true}),Encoding.UTF8);
                        Step("SEM ALTERAÇÕES: "+pageCount+" folhas reutilizadas");return previous;
                    }
                }
            }
            using(var group=new TransactionGroup(doc,"PAG - detalhes compactos em até 3 folhas"))
            {
                group.Start();
                try
                {
                    Tx(doc,"PAG - gerar detalhes compactos sem isométricas",()=>{
                        foreach(var sheet in ownedSheets)
                        {
                            var views=sheet.GetAllPlacedViews();
                            if(views.Any(id=>string.IsNullOrEmpty(Read(doc.GetElement(id),"OwnerKey"))))
                                throw new InvalidOperationException("A folha "+sheet.SheetNumber+" contém vistas manuais; revisão necessária.");
                            if(views.Count>0)doc.Delete(views);doc.Delete(sheet.Id);
                        }
                        var sheets=new List<ViewSheet>();var bounds=new List<BoundingBoxXYZ>();
                        var numbers=new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s=>s.SheetNumber));
                        var sources=analyzed.Select(p=>p.Element).ToList();
                        for(int page=0;page<pageCount;page++)
                        {
                            string number="PAG-D"+(page+1).ToString("00");
                            if(numbers.Contains(number))throw new InvalidOperationException("A numeração "+number+" já pertence a uma folha não gerada.");
                            var sheet=ViewSheet.Create(doc,titleBlock.Id);sheet.SheetNumber=number;
                            sheet.Name="DETALHAMENTO DE CHAPAS - "+(page+1)+"/"+pageCount;
                            Tag(sheet,scope,fingerprint,"sheet",sources);doc.Regenerate();sheets.Add(sheet);
                            var block=new FilteredElementCollector(doc,sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().First();
                            var box=block.get_BoundingBox(sheet);bounds.Add(box);
                            var text=TextType(doc,"PAG Auto - 2mm",2);
                            Text(doc,sheet,new XYZ(box.Min.X+25/Mm,box.Min.Y+83/Mm,0),
                                "UNIDADE: mm. Conferir observações dos itens antes de emitir. Contornos extraídos: execute Gerar detalhes após alterar o modelo.",
                                text,(box.Max.X-box.Min.X)*Mm-50);
                        }
                        foreach(var plan in plans)
                        {
                            var b=bounds[plan.Page];double left=b.Min.X*Mm+25,top=b.Max.Y*Mm-12;
                            double w=((b.Max.X-b.Min.X)*Mm-45)/3,h=((b.Max.Y-b.Min.Y)*Mm-103)/rows;
                            if(w<180||h<150)throw new InvalidOperationException("Os detalhes não cabem em 3 folhas neste formato; nenhum detalhe foi omitido.");
                            var panel=new Panel{Left=left+plan.Column*w,Top=top-plan.Row*h,W=w*plan.Span-5,H=h-5};
                            report.Packages.Add(CreateCompactPackage(doc,plan,sheets[plan.Page],panel,detailType,viewportType));
                        }
                        report.Created=pageCount;
                        var schema=ReportSchema();
                        foreach(var sheet in sheets)
                        {
                            var entity=new Entity(schema);entity.Set(schema.GetField("ReportJson"),JsonSerializer.Serialize(report));sheet.SetEntity(entity);
                        }
                    });
                    foreach(var package in report.Packages)
                        foreach(var expected in package.ExpectedDimensions)
                        {
                            var dimension=doc.GetElement(new ElementId(expected.Key)) as Dimension;
                            double tolerance=package.AngularDimensions.Contains(expected.Key)?.0001:.15/Mm;
                            if(dimension==null||!dimension.Value.HasValue||Math.Abs(dimension.Value.Value-expected.Value)>tolerance)
                                throw new InvalidOperationException("A cota "+expected.Key+" mudou após a transação; lote revertido.");
                        }
                    group.Assimilate();
                }
                catch(Exception error){group.RollBack();report.Created=0;report.Packages.Clear();report.Messages.Add(error.Message);Step("REVERTIDO: "+error);}
            }
            File.WriteAllText(report.File,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}),Encoding.UTF8);
            Step("FIM: "+report.Created+" folhas; "+report.Packages.Count+" detalhes; sem isométricas");return report;
        }
    }
    [Transaction(TransactionMode.Manual)]
    public class GenerateDetailsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData command,ref string message,ElementSet elements)
        {
            try
            {
                var ui=command.Application.ActiveUIDocument;if(ui==null)return Result.Cancelled;
                // Trocar de vista antes de reconstruir um pacote que esteja aberto.
                if(ui.ActiveView.Name.StartsWith("PAG AUTO") || ui.ActiveView is ViewSheet sheet && sheet.SheetNumber.StartsWith("PAG-"))
                {
                    var safe=new FilteredElementCollector(ui.Document).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v=>!v.IsTemplate && !v.Name.StartsWith("PAG AUTO"));
                    if(safe!=null)ui.ActiveView=safe;
                }
                var scopeIds=ProjectFlow.PlateScope(ui.Document,ui.Selection.GetElementIds().Select(id=>id.Value).ToArray());
                var report=AutoDetails.Generate(ui.Document,scopeIds);
                var first=report.Packages.FirstOrDefault(p=>p.SheetId>0);if(first!=null)ui.ActiveView=(View)ui.Document.GetElement(new ElementId(first.SheetId));
                new TaskDialog("RVT RM 1.1 — Geração automática") { MainInstruction=report.Created+" pranchas geradas",MainContent="Basta preencher o ITEM nas chapas e executar este comando.\n"+report.Unchanged+" pranchas já estavam atualizadas.\nConsulte as observações de conferência nas folhas.",ExpandedContent=report.ToText(),CommonButtons=TaskDialogCommonButtons.Close }.Show();
                return Result.Succeeded;
            }
            catch(Exception error){/* 29/10/2026 (ensaio, item 2): sem message - o Revit repetia a mensagem */TaskDialog.Show("RVT RM 1.1 — Geração automática",error.Message);return Result.Cancelled;}
        }
    }
}
