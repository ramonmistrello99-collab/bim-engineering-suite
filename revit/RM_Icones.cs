// Biblioteca vetorial compartilhada pelo RVT RM e AS RM. Cada add-in incorpora
// esta fonte, sem imagens externas ou dependências adicionais.
using System;
using System.Collections.Generic;
using M = System.Windows.Media;
namespace PAGold.RM
{
    internal static class Icones
    {
        public static readonly M.Color GuardaCorpo = Rgb(39,115,203), Caldeiraria = Rgb(0,143,138),
            Escadas = Rgb(213,133,20), Integracao = Rgb(125,91,203), Detalhamento = Rgb(43,151,98),
            Analitico = Rgb(215,84,91), Ajuda = Rgb(100,119,140);
        static readonly M.Color Tinta = Rgb(45,65,85), Papel = Rgb(248,251,255), Ouro = Rgb(238,166,38);
        static readonly Dictionary<(string,M.Color,int),M.ImageSource> Cache = new();
        static M.Color Rgb(byte r,byte g,byte b) => M.Color.FromRgb(r,g,b);
        static M.Color Claro(M.Color c) => Rgb((byte)(216+c.R*0.12),(byte)(216+c.G*0.12),(byte)(216+c.B*0.12));
        static readonly Dictionary<string,(string desenho,M.Color cor)> Botoes = new()
        {
            ["PAG_DT_Fluxo"]=("fluxo",Detalhamento), ["PAG_DT_GerarAuto"]=("prancha",Detalhamento),
            ["PAG_DT_Auditar"]=("conferir",Detalhamento), ["PAG_DT_Titulos"]=("titulos",Detalhamento),
            ["PAG_DT_Enquadrar"]=("enquadrar",Detalhamento), ["PAG_DT_Cotar"]=("cotas",Detalhamento),
            ["PAG_DT_Ajuda"]=("ajuda",Ajuda), ["PAG_AN_Simular"]=("simular",Analitico),
            ["PAG_AN_Gerar"]=("portico",Analitico), ["PAG_AN_Verificar"]=("verificar-modelo",Analitico),
            ["PAG_AN_Ler"]=("robot-ler",Analitico), ["PAG_AN_Robot"]=("robot-enviar",Analitico)
        };
        public static M.ImageSource PorBotao(string nome,int px)
            => Botoes.TryGetValue(nome,out var b) ? Desenha(b.desenho,b.cor,px) : Desenha("ajuda",Ajuda,px);
        // Tela fixa, fundo transparente e halo claro para os dois temas.
        // Em 16 px simplificamos detalhes e reforçamos os traços.
        public static M.ImageSource Desenha(string desenho,M.Color cor,int px)
        {
            if(px<1) throw new ArgumentOutOfRangeException(nameof(px));
            var chave=(desenho,cor,px);
            lock(Cache)
            {
                if(Cache.TryGetValue(chave,out var cached)) return cached;
                var tela=new Tela(cor,px<=20); tela.Desenhar(desenho);
                tela.Grupo.Transform=new M.ScaleTransform(px/32.0,px/32.0);
                var imagem=new M.DrawingImage(tela.Grupo); imagem.Freeze();
                Cache[chave]=imagem; return imagem;
            }
        }
        sealed class Tela
        {
            internal readonly M.DrawingGroup Grupo=new();
            readonly M.Color cor,suave;
            readonly bool pequeno;
            internal Tela(M.Color cor,bool pequeno)
            {
                this.cor=cor; suave=Claro(cor); this.pequeno=pequeno;
                Grupo.Children.Add(new M.GeometryDrawing(M.Brushes.Transparent,null,
                    new M.RectangleGeometry(new System.Windows.Rect(0,0,32,32))));
            }
            static M.Pen Caneta(M.Color c,double w)=>new(new M.SolidColorBrush(c),w)
            {StartLineCap=M.PenLineCap.Round,EndLineCap=M.PenLineCap.Round,LineJoin=M.PenLineJoin.Round};
            void Forma(string path,M.Color fill,M.Color? stroke=null,double w=1.5)
            {
                var g=M.Geometry.Parse(path); w=pequeno?Math.Max(w,1.85):w;
                Grupo.Children.Add(new M.GeometryDrawing(null,Caneta(M.Colors.White,w+1.3),g));
                Grupo.Children.Add(new M.GeometryDrawing(new M.SolidColorBrush(fill),Caneta(stroke??Tinta,w),g));
            }
            void Linha(string path,M.Color? stroke=null,double w=1.5,bool halo=false)
            {
                var g=M.Geometry.Parse(path); w=pequeno?Math.Max(w,1.85):w;
                if(halo) Grupo.Children.Add(new M.GeometryDrawing(null,Caneta(M.Colors.White,w+1.3),g));
                Grupo.Children.Add(new M.GeometryDrawing(null,Caneta(stroke??Tinta,w),g));
            }
            void Folha()
            {
                Forma("M6,3 H20 L26,9 V29 H6 Z",Papel);
                Forma("M20,3 V9 H26 Z",suave,cor,1.2);
                if(!pequeno) Linha("M10,12 H17",cor,1.6);
            }
            void Selo(string acao,M.Color? color=null)
            {
                Forma("M30,24 A6,6 0 1 1 18,24 A6,6 0 1 1 30,24 Z",color??cor,M.Colors.White,1.5);
                switch(acao)
                {
                    case "ok": Linha("M21,24 L23,26 L27,22",M.Colors.White,1.9); break;
                    case "mais": Linha("M21,24 H27 M24,21 V27",M.Colors.White,1.8); break;
                    case "baixo": Linha("M24,20.5 V27 M21,24 L24,27 L27,24",M.Colors.White,1.8); break;
                    case "atualizar": Linha("M27,24 A3,3 0 1 1 25,21 M25,20 V22 H28",M.Colors.White,1.5); break;
                }
            }
            void Guarda()
            {
                Linha("M4,11 L27,5 M4,17 L27,11 M7,11 V27 M16,8 V24 M25,6 V22",cor,2.5,true);
                Forma("M3,27 L7,25 L11,27 L7,29 Z",suave,cor,1.1);
                if(!pequeno) Forma("M21,23 L25,21 L29,23 L25,25 Z",suave,cor,1.1);
            }
            void Virola()
            {
                Forma("M6,8 V24 C6,30 25,30 25,24 V8 Z",suave);
                Forma("M6,8 C6,2 25,2 25,8 C25,14 6,14 6,8 Z",Papel,cor);
                Linha("M6,23 C6,28 25,28 25,23",cor);
                if(!pequeno) Linha("M21,13 V22",cor,1.1);
            }
            void Marinheiro()
            {
                Forma("M7,6 C7,1 25,1 25,6 V25 C25,30 7,30 7,25 Z",suave,cor);
                Linha("M7,7 C7,12 25,12 25,7 M7,21 C7,26 25,26 25,21",cor,1.2);
                Linha("M12,6 V28 M20,6 V28 M12,12 H20 M12,18 H20 M12,24 H20",Tinta,1.9);
                if(!pequeno) Linha("M7,14 C7,19 25,19 25,14",cor,1.1);
            }
            void Modelo()
            {
                Linha("M5,27 V10 L16,4 L27,10 V27 M5,10 H27 M5,10 L27,27 M27,10 L5,27",cor,2.1,true);
                Forma("M2,27 H8 V29 H2 Z",suave,Tinta,1);
                Forma("M24,27 H30 V29 H24 Z",suave,Tinta,1);
                if(!pequeno) foreach(var p in new[]{"M7,10 A2,2 0 1 1 3,10 A2,2 0 1 1 7,10 Z","M29,10 A2,2 0 1 1 25,10 A2,2 0 1 1 29,10 Z","M18,4 A2,2 0 1 1 14,4 A2,2 0 1 1 18,4 Z"}) Forma(p,Papel,cor,1.1);
            }
            internal void Desenhar(string nome)
            {
                switch(nome)
                {
                    case "guarda-corpo": Guarda(); break;
                    case "familia": Guarda(); Selo("baixo"); break;
                    case "viga":
                        Forma("M4,6 H20 V11 H15 V23 H20 V28 H4 V23 H9 V11 H4 Z",suave,cor,1.7);
                        Linha("M26,6 V27 M23,9 L26,6 L29,9 M23,24 L26,27 L29,24",Ouro,2,true); break;
                    case "escada":
                    case "atualizar-escadas":
                        Forma("M3,27 H10 V22 H16 V17 H22 V12 H28 V17 H25 V22 H19 V27 H13 V29 H3 Z",suave,cor);
                        Linha("M4,18 L26,4 M8,16 V23 M18,10 V17 M26,4 V11",cor,2.2,true);
                        if(nome=="atualizar-escadas") Selo("atualizar"); break;
                    case "virola": Virola(); break;
                    case "atualizar-chapas": Virola(); Selo("atualizar"); break;
                    case "marinheiro": Marinheiro(); break;
                    case "atualizar-marinheiro": Marinheiro(); Selo("atualizar"); break;
                    case "exemplos":
                        Forma("M3,8 L10,4 L17,8 V18 L10,22 L3,18 Z",suave,cor);
                        Linha("M3,8 L10,12 L17,8 M10,12 V22",cor,1.2);
                        Forma("M18,11 L27,11 L30,27 Q23,30 15,27 Z",suave,cor);
                        Forma("M18,11 Q22,7 27,11 Q23,15 18,11 Z",Papel,cor,1.2); break;
                    case "exemplos-escadas":
                        Linha("M5,7 V27 M12,4 V24 M5,11 L12,8 M5,17 L12,14 M5,23 L12,20",cor,2.3,true);
                        Forma("M18,6 Q23,1 28,6 V25 Q23,30 18,25 Z",suave,cor);
                        Linha("M21,7 V26 M25,7 V26 M21,12 H25 M21,18 H25 M21,24 H25",Tinta,1.5); break;
                    case "furo":
                        Forma("M3,13 L22,6 L29,12 V23 L10,29 L3,23 Z",suave,cor);
                        Linha("M3,13 L10,19 L29,12 M10,19 V29",cor,1.2);
                        Forma("M22,15 A4,3 0 1 1 14,15 A4,3 0 1 1 22,15 Z",Papel,Tinta,1.4);
                        Linha("M18,3 V9 M15,6 H21",Ouro,2,true); break;
                    case "exportar":
                    case "importar":
                        Forma("M4,9 L12,5 L20,9 V23 L12,27 L4,23 Z",suave,cor);
                        Linha("M4,9 L12,13 L20,9 M12,13 V27",cor,1.3);
                        if(nome=="exportar") Linha("M17,17 H29 M25,13 L29,17 L25,21",cor,3,true);
                        else Linha("M29,17 H17 M21,13 L17,17 L21,21",cor,3,true); break;
                    case "verificar":
                    case "conferir":
                        Folha(); Linha("M10,16 H20 M10,20 H16 M10,24 H14",cor,1.4); Selo("ok",Detalhamento); break;
                    case "prancha":
                        Folha(); Forma("M10,16 L17,13 L22,16 V23 L15,26 L10,23 Z",suave,cor,1.1);
                        if(!pequeno) Linha("M10,16 L15,19 L22,16 M15,19 V26",cor,1.1);
                        Selo("mais",Detalhamento); break;
                    case "entregar":
                        Forma("M3,11 L16,5 L28,11 V24 L16,30 L3,24 Z",suave,cor);
                        Linha("M3,11 L16,17 L28,11 M16,17 V30",cor,1.5);
                        Forma("M10,8 L22,14 V19 L18,21 V16 L6,10 Z",Ouro,Ouro,0.6); Selo("ok",Detalhamento); break;
                    case "fluxo":
                        Linha("M10,9 H24 V23 H10",cor,2.1,true);
                        Forma("M3,3 H14 V14 H3 Z",suave,cor);
                        Forma("M18,18 H29 V29 H18 Z",cor,cor);
                        Forma("M22,21 L26,23.5 L22,26 Z",M.Colors.White,M.Colors.White,0.5);
                        Linha("M14,20 L10,23 L14,26",cor,2,true); break;
                    case "cotas":
                        Forma("M7,7 L23,4 L26,20 L10,23 Z",suave,cor);
                        if(!pequeno) Linha("M11,12 L20,10 M12,16 L18,15",cor,1.1);
                        Linha("M6,27 H28 M8,24 V30 M26,24 V30 M3,7 V22 M2,9 H5 M2,20 H5",Ouro,1.6,true); break;
                    case "opcoes":
                        Linha("M6,4 V28 M16,4 V28 M26,4 V28",Tinta,2,true);
                        Forma("M10,11 A4,4 0 1 1 2,11 A4,4 0 1 1 10,11 Z",cor,cor);
                        Forma("M20,22 A4,4 0 1 1 12,22 A4,4 0 1 1 20,22 Z",suave,cor);
                        Forma("M30,9 A4,4 0 1 1 22,9 A4,4 0 1 1 30,9 Z",Ouro,Ouro); break;
                    case "lista":
                        Folha(); Forma("M10,15 H22 V25 H10 Z",suave,cor,1.1);
                        Linha("M14,15 V25 M10,20 H22",cor,1.1);
                        if(!pequeno) Linha("M10,17.5 H22 M10,22.5 H22",cor,1); break;
                    case "emissao":
                        Folha(); Linha("M10,17 H21 M10,21 H17 M10,25 H14",cor,1.3);
                        Forma("M17,24 L26,15 L29,18 L20,27 L16,28 Z",Ouro,Tinta,1.2);
                        if(!pequeno) Linha("M24,17 L27,20",Tinta,1); break;
                    case "cadastro":
                        Folha(); Linha("M10,15 H20 M10,19 H17 M10,23 H14",cor,1.4);
                        Selo("mais"); break;
                    case "marcas":
                        Forma("M3,8 H20 L29,17 L20,26 H3 Z",suave,cor);
                        Linha("M10,12 L8,22 M16,12 L14,22 M6,15 H19 M5,19 H18",cor,1.7);
                        if(!pequeno) Forma("M25,17 A1.3,1.3 0 1 1 22.4,17 A1.3,1.3 0 1 1 25,17 Z",Papel,cor,0.7); break;
                    case "tags":
                        Forma("M4,5 H18 L28,15 L18,25 L4,11 Z",suave,cor);
                        Forma("M4,11 H17 L27,21 L18,30 L4,17 Z",Papel,cor);
                        Forma("M11,16 A1.5,1.5 0 1 1 8,16 A1.5,1.5 0 1 1 11,16 Z",cor,cor,0.5);
                        if(!pequeno) Linha("M15,19 L21,25",cor,1.4); break;
                    case "andamento":
                        Forma("M29,16 A13,13 0 1 1 3,16 A13,13 0 1 1 29,16 Z",Papel);
                        Linha("M16,3 A13,13 0 0 1 29,16",Detalhamento,3.2);
                        Linha("M16,8 V16 L22,20",cor,2);
                        if(!pequeno) Linha("M7,16 H8 M16,24 V25",cor,1.2); break;
                    case "selecao":
                        Linha("M3,10 V4 H10 M17,4 H23 V10 M3,17 V23 H10",cor,2,true);
                        Forma("M13,12 L28,21 L21,23 L18,30 Z",suave,Tinta,1.6); break;
                    case "pasta":
                        Forma("M3,7 H12 L15,10 H28 V27 H3 Z",suave,cor);
                        Forma("M3,14 H30 L26,28 H3 Z",Ouro,Tinta);
                        if(!pequeno) Linha("M7,18 H23",Papel,1.3); break;
                    case "titulos":
                        Folha(); Forma("M9,14 H23 V19 H9 Z",suave,cor,1);
                        Linha("M11,23 H21 M11,26 H17",cor,1.2); break;
                    case "enquadrar":
                        Linha("M3,10 V3 H10 M22,3 H29 V10 M29,22 V29 H22 M10,29 H3 V22",cor,2.2,true);
                        Forma("M10,10 H22 V22 H10 Z",suave,cor);
                        if(!pequeno) Linha("M13,16 H19 M16,13 V19",cor,1.2); break;
                    case "portico": Modelo(); break;
                    case "simular":
                        Modelo(); Linha("M24,23 L29,29",Ouro,3,true);
                        Forma("M26,19 A7,7 0 1 1 12,19 A7,7 0 1 1 26,19 Z",Papel,cor,2);
                        if(!pequeno) Linha("M15,19 H18 L20,16 L22,21",cor,1.2); break;
                    case "verificar-modelo": Modelo(); Selo("ok",Detalhamento); break;
                    case "robot-enviar":
                    case "robot-ler":
                        Modelo();
                        if(nome=="robot-enviar") Linha("M14,22 H29 M25,18 L29,22 L25,26",Integracao,3,true);
                        else Linha("M29,22 H14 M18,18 L14,22 L18,26",Integracao,3,true); break;
                    case "atualizar":
                        Linha("M26,12 A11,11 0 1 0 27,20 M26,4 V12 H18",cor,3,true); break;
                    default:
                        Forma("M29,16 A13,13 0 1 1 3,16 A13,13 0 1 1 29,16 Z",suave,cor);
                        Linha("M12,12 A4,4 0 1 1 18,15.5 Q16,17 16,19",cor,2.1);
                        Linha("M16,24 V24.2",cor,2.5); break;
                }
            }
        }
    }
}
