using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace PAGold.RevitTools
{
    static partial class Marinheiro
    {

        /// <summary>Cria o .rfa (modelo genérico métrico baseado em plano de trabalho) com os parâmetros de instância e 1 tipo "PRJ0001".</summary>
        public static void CriaFamilia(Autodesk.Revit.ApplicationServices.Application app)
        {
            if (!File.Exists(Chapas.Modelo)) throw new FileNotFoundException("modelo de família não encontrado", Chapas.Modelo);
            Document fd = app.NewFamilyDocument(Chapas.Modelo);
            try
            {
                using (var t = new Transaction(fd, "PAG - família escada marinheiro"))
                {
                    t.Start();
                    fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_WORK_PLANE_BASED)?.Set(1);
                    fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALWAYS_VERTICAL)?.Set(0);
                    var fm = fd.FamilyManager; var pars = new Dictionary<string, FamilyParameter>();
                    foreach (var (n, tp, _, dica) in Pars)
                    {
                        var p = fm.AddParameter(n, n == "PAG_Marca" ? GroupTypeId.IdentityData : GroupTypeId.Geometry, tp == 'L' ? SpecTypeId.Length : tp == 'S' ? SpecTypeId.Boolean.YesNo : SpecTypeId.String.Text, true);
                        try { fm.SetDescription(p, dica); } catch { }
                        pars[n] = p;
                    }
                    // símbolo: cruz na origem (face da estrutura) + seta de 600 mm no sentido de quem sobe (+Y)
                    double c = 100 / PE;
                    var spXY = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(new XYZ(-3 * c, 0, 0), new XYZ(3 * c, 0, 0)), spXY);
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(XYZ.Zero, new XYZ(0, 6 * c, 0)), spXY);
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(new XYZ(0, 6 * c, 0), new XYZ(-0.6 * c, 5 * c, 0)), spXY);
                    fd.FamilyCreate.NewModelCurve(Line.CreateBound(new XYZ(0, 6 * c, 0), new XYZ(0.6 * c, 5 * c, 0)), spXY);
                    fm.NewType("PRJ0001");
                    foreach (var (n, tp, v, _) in Pars)
                    {
                        var p = pars[n];
                        if (tp == 'T') fm.Set(p, v); else if (tp == 'S') fm.Set(p, int.Parse(v, CI)); else fm.Set(p, double.Parse(v, CI) / PE);
                    }
                    t.Commit();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Rfa));
                fd.SaveAs(Rfa, new SaveAsOptions { OverwriteExistingFile = true });
                File.WriteAllText(Rfa + ".versao", VERSAO.ToString(CI));
            }
            finally { fd.Close(false); }
        }
    }
}
