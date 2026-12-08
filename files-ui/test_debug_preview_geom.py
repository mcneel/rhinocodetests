#! python3
import Rhino.Geometry as rg

point = rg.Point3d(1, 2, 3)
line = rg.Line(rg.Point3d(0, 0, 0), rg.Point3d(10, 5, 0))
circle = rg.Circle(rg.Plane.WorldXY, 5).ToNurbsCurve()
sphere = rg.Sphere(rg.Point3d(0, 0, 0), 4).ToBrep()
box = rg.Box(rg.Plane.WorldXY, rg.Interval(0, 5), rg.Interval(0, 3), rg.Interval(0, 2)).ToBrep()
mesh = rg.Mesh.CreateFromBrep(sphere, rg.MeshingParameters.Default)[0]
geometry = [circle, sphere, box]

print("break here")  # breakpoint on this line