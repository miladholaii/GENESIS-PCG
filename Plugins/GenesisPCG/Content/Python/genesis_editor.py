import json
from pathlib import Path
import unreal as u
from genesis_core import wall, pavement

ROOT = Path(__file__).parent
OUTPUT = '/Game/Genesis/'
E = u.EditorAssetLibrary


def material():
    path = OUTPUT+'M_GenesisTint'
    if E.does_asset_exist(path):
        return E.load_asset(path)
    m = u.AssetToolsHelpers.get_asset_tools().create_asset('M_GenesisTint',OUTPUT.rstrip('/'),u.Material,u.MaterialFactoryNew())
    graph = u.MaterialEditingLibrary
    color = graph.create_material_expression(m,u.MaterialExpressionVertexColor,-350,0)
    if not graph.connect_material_property(color,'',u.MaterialProperty.MP_BASE_COLOR):
        raise RuntimeError('Vertex color connection failed')
    graph.recompile_material(m)
    E.save_loaded_asset(m)
    return m


def bake(name, data):
    verts,faces,colors = data
    buf = u.GeometryScriptSimpleMeshBuffers()
    buf.vertices = [u.Vector(*v) for v in verts]
    buf.triangles = [u.IntVector(*f) for f in faces]
    buf.vertex_colors = [u.LinearColor(*c,1) for c in colors]
    buf.uv0 = [u.Vector2D(x/100,y/100) for x,y,z in verts]
    dm = u.DynamicMesh()
    dm.append_buffers_to_mesh(buf)
    assert dm.get_triangle_count()==len(faces)
    u.GeometryScript_Normals.compute_split_normals(dm,u.GeometryScriptSplitNormalsOptions(),u.GeometryScriptCalculateNormalsOptions())
    path = OUTPUT+name
    k = 1
    while E.does_asset_exist(path):
        path = OUTPUT+name+'_'+str(k)
        k += 1
    sm,outcome = u.GeometryScript_NewAssetUtils.create_new_static_mesh_asset_from_mesh(dm,path,u.GeometryScriptCreateNewStaticMeshAssetOptions())
    if not sm:
        raise RuntimeError(str(outcome))
    sm.set_material(0,material())
    if not E.save_loaded_asset(sm,False):
        raise RuntimeError('Save failed '+path)
    u.log(f'GENESIS {path} triangles={len(faces)}')
    return sm


def generate(mode='both', spawn=True):
    cfg = json.loads((ROOT/'settings.json').read_text(encoding='utf-8-sig'))
    assets = []
    actors = u.get_editor_subsystem(u.EditorActorSubsystem)
    if mode in ('both','wall','spline'):
        points = cfg['points_cm']
        closed = cfg['closed']
        origin = u.Vector(*cfg['origin_cm'])
        sample = None
        if mode=='spline':
            selected = actors.get_selected_level_actors()
            spline = selected[0].get_component_by_class(u.SplineComponent) if len(selected)==1 else None
            if not spline:
                raise ValueError('Select one actor with a Spline Component')
            space = u.SplineCoordinateSpace.WORLD
            origin = spline.get_location_at_spline_point(0,space)
            closed = spline.is_closed_loop()
            points = []
            for i in range(spline.get_number_of_spline_points()):
                v = spline.get_location_at_spline_point(i,space)-origin
                points.append([v.x,v.y,v.z])
        if cfg['trace_ground']:
            world = u.get_editor_subsystem(u.UnrealEditorSubsystem).get_editor_world()
            def sample(x,y,z):
                p = origin+u.Vector(x,y,z)
                dz = u.Vector(0,0,5000)
                hit = u.SystemLibrary.line_trace_single(world,p+dz,p-dz,u.TraceTypeQuery.TRACE_TYPE_QUERY1,True,selected if mode=='spline' else [],u.DrawDebugTrace.NONE)
                if hit is None:
                    raise ValueError(f'No ground at {p}')
                return hit.to_tuple()[4].z-origin.z-3
        data = wall(points,cfg['thickness_cm'],cfg['height_cm'],closed,sample,cfg['step_cm'])
        assets.append((bake('SM_Wall',data),origin))
    if mode in ('both','paving'):
        data,stats = pavement(ROOT/cfg['mask'],cfg['width_cm'],cfg['seed'],cfg['crack_probability'],cfg['tile_id'])
        u.log(f'GENESIS stones={stats[0]} cracks={stats[1]}')
        assets.append((bake('SM_Paving',data),u.Vector(*cfg['paving_origin_cm'])))
    if spawn:
        with u.ScopedEditorTransaction('Place Genesis meshes'):
            for sm,p in assets:
                place(actors,sm,p)
    return assets



def place(actors,sm,p):
    actor = actors.spawn_actor_from_class(u.StaticMeshActor,p)
    if not actor:
        raise RuntimeError('Mesh saved, placement failed')
    actor.static_mesh_component.set_static_mesh(sm)
    actor.set_actor_label(sm.get_name())
    return actor
