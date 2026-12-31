"""Embedded in GenesisLayout. Geometry is built here during the Houdini Cook."""
import json
import math
import hou

node = hou.pwd()
geometry = node.geometry()
source = node.parent().evalParm("layout")
if not source:
    raise hou.NodeError("Set the Genesis layout input.")

with open(source, encoding="utf-8") as file:
    layout = json.load(file)
if layout.get("schema") != 1:
    raise hou.NodeError("Unsupported Genesis layout version.")

id_attr = geometry.addAttrib(hou.attribType.Prim, "genesis_id", "")
height_attr = geometry.addAttrib(hou.attribType.Prim, "genesis_height", 1.0)
color_attr = geometry.addAttrib(hou.attribType.Prim, "Cd", (.55, .55, .55))
mat_attr = geometry.addAttrib(hou.attribType.Prim, "unreal_material", "")
uv_attr = geometry.addAttrib(hou.attribType.Vertex, "uv", (0.0, 0.0, 0.0))
material = "/Engine/EngineDebugMaterials/VertexColorMaterial.VertexColorMaterial"
roles = {0x63727E: "road", 0x9B8464: "road", 0xA09991: "road",
         0xF3E5C7: "curb", 0xCAC3AA: "walk"}


def emit(points, faces, item, colors=None):
    if not faces:
        return
    handles = geometry.createPoints(points)
    polys = geometry.createPolygons([[handles[i] for i in face] for face in faces])
    color = (.19, .23, .29) if item["road"] else (.35, .65, .56)
    for i, poly in enumerate(polys):
        poly.setAttribValue(id_attr, item["id"])
        poly.setAttribValue(height_attr, float(item.get("size", 1.0)))
        override = item.get("materials", {})
        role = roles.get(colors[i]) if colors else ("road" if item["road"] else None)
        poly.setAttribValue(mat_attr, override.get(role, material))
        # Deck UVs use the ground plane. Curb faces need an independent
        # vertical axis or north/south faces collapse to a line in UV space.
        normal = poly.normal() if item["road"] else None
        vertical = normal is not None and abs(normal[1]) < max(abs(normal[0]), abs(normal[2]))
        if vertical:
            length = math.hypot(normal[0], normal[2])
            along_x, along_z = normal[2] / length, -normal[0] / length
        for vertex in poly.vertices():
            x, y, z = vertex.point().position()
            if vertical:
                uv = (x * along_x + z * along_z, y, 0.0)
            else:
                uv = (x, z if item["road"] else z + y, 0.0)
            vertex.setAttribValue(uv_attr, uv)
        rgb = color if not colors else tuple(((colors[i] >> bit) & 255) / 255 for bit in (16, 8, 0))
        poly.setAttribValue(color_attr, rgb)


def ring_deck(points, item):
    vertices = []
    for i, (x, y, z) in enumerate(points):
        before, after = points[i-1], points[(i+1) % len(points)]
        dx, dz = after[0]-before[0], after[2]-before[2]
        length = math.hypot(dx, dz)
        if length < 1e-4:
            raise hou.NodeError(f"Collapsed closed road {item['id']}.")
        width = item["size"] / 2 / length
        vertices.extend([(x-dz*width, y+.22, z+dx*width),
                         (x+dz*width, y+.22, z-dx*width)])
    faces = [(2*i, 2*((i+1)%len(points)), 2*((i+1)%len(points))+1, 2*i+1)
             for i in range(len(points))]
    emit(vertices, faces, item)


def sidewalk_beds(points, faces, colors, item):
    planting = item.get("planting")
    if not planting or not colors:
        return
    settings = planting["settings"]
    stations = planting["stations"]
    segments = []
    traveled = 0.0
    for a,b in zip(stations, stations[1:]):
        dx,dz = b[0]-a[0], b[1]-a[1]
        run = math.hypot(dx,dz)
        if run > 1e-5:
            segments.append((a,dx/run,dz/run,run,traveled))
            traveled += run
    if not segments:
        return
    vertices, beds = [], []
    def lerp(a,b,t):
        return tuple(x+(y-x)*t for x,y in zip(a,b))
    for face, color in zip(faces,colors):
        if color != 0xCAC3AA:
            continue
        a,d,c,b = [points[i] for i in face]
        width = math.dist(a,d)
        if width < 1.15:
            continue
        x,z = ((a[k]+b[k]+c[k]+d[k])*.25 for k in (0,2))
        closest = None
        for start,dx,dz,run,distance in segments:
            ux,uz = x-start[0],z-start[1]
            along = min(run,max(0,ux*dx+uz*dz))
            gap = (ux-along*dx)**2+(uz-along*dz)**2
            if closest is None or gap < closest[0]:
                closest = (gap,dx*uz-dz*ux,distance+along)
        _,cross,distance = closest
        side = "R" if cross > 0 else "L"
        if not settings.get("plant"+side) or settings.get("left" if side=="L" else "right",0)<1.15:
            continue
        model = settings.get("bed"+side,"Rectangle")
        spacing = max(4,planting["spacing"])
        phase = distance % spacing
        if model != "Continuous" and phase > 1.6:
            continue
        fraction = min(.7,.82/width)
        t0,t1 = 1-fraction-.08,.92
        taper = .12*fraction if model == "Tapered" and (phase < .5 or phase > 1.1) else 0
        corners = [lerp(a,d,t0+taper),lerp(a,d,t1-taper),lerp(b,c,t1),lerp(b,c,t0)]
        i = len(vertices)
        vertices.extend((x,y+.018,z) for x,y,z in corners)
        beds.append((i,i+1,i+2,i+3))
    if beds:
        emit(vertices,beds,item,[0x796044]*len(beds))


for item in layout["items"]:
    if item["road"] != ROADS_ONLY:
        continue
    values = iter(item["points"])
    points = list(zip(values, values, values))
    if item.get("closed", False):
        if ROADS_ONLY:
            ring_deck(points, item)
            continue
        area = sum(a[0]*b[2]-b[0]*a[2] for a,b in zip(points, points[1:]+points[:1]))
        if abs(area) < .001:
            raise hou.NodeError(f"Degenerate footprint {item['id']}.")
        # Houdini's vertical axis is Y. Orient faces so extrusion grows upward.
        face = tuple(reversed(range(len(points)))) if area < 0 else tuple(range(len(points)))
        emit([(x, item["base"], z) for x,_,z in points], [face], item)
    elif item.get("quads"):
        faces = [(i, i+3, i+2, i+1) for i in range(0,len(points),4)]
        colors = item.get("colors")
        emit(points, faces, item, colors)
        sidewalk_beds(points, faces, colors, item)
    else:
        indices = iter(item["indices"])
        emit(points, list(zip(indices, indices, indices)), item)
