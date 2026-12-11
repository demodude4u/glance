// The CAD samples the test suites open, made with OpenCascade so that any machine that can build Glance has them:
//   rounded-cube.step   a 10 mm cube with every edge rounded (1.5 mm), STEP in millimeters
//   Cube 10x10.igs      a plain 10 mm cube, IGES in millimeters
// Built and run by tools/make_cad_samples.py.
#include <BRepFilletAPI_MakeFillet.hxx>
#include <BRepPrimAPI_MakeBox.hxx>
#include <IGESControl_Controller.hxx>
#include <IGESControl_Writer.hxx>
#include <Interface_Static.hxx>
#include <STEPControl_Writer.hxx>
#include <TopExp.hxx>
#include <TopTools_IndexedMapOfShape.hxx>
#include <TopoDS.hxx>
#include <string>

int main(int argc, char** argv)
{
    if (argc != 2) return 2;
    const std::string dir = argv[1];
    const TopoDS_Shape box = BRepPrimAPI_MakeBox(10.0, 10.0, 10.0).Shape();

    // Each edge once (an explorer would meet every edge twice, once from each of its faces).
    TopTools_IndexedMapOfShape edges;
    TopExp::MapShapes(box, TopAbs_EDGE, edges);
    BRepFilletAPI_MakeFillet fillet(box);
    for (int i = 1; i <= edges.Extent(); i++) fillet.Add(1.5, TopoDS::Edge(edges(i)));
    fillet.Build();
    if (!fillet.IsDone()) return 3;

    Interface_Static::SetCVal("write.step.unit", "MM");
    STEPControl_Writer step;
    if (step.Transfer(fillet.Shape(), STEPControl_AsIs) != IFSelect_RetDone) return 4;
    if (step.Write((dir + "\\rounded-cube.step").c_str()) != IFSelect_RetDone) return 5;

    IGESControl_Controller::Init();
    IGESControl_Writer iges("MM", 1);          // 1: write solids as B-rep
    if (!iges.AddShape(box)) return 6;
    iges.ComputeModel();
    if (!iges.Write((dir + "\\Cube 10x10.igs").c_str())) return 7;
    return 0;
}
