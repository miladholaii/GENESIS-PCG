"""Editor-only Houdini backend for Genesis Studio plans."""
import json
import os
from pathlib import Path
import time
import uuid
import unreal as ue

ROOT = Path(ue.Paths.convert_relative_path_to_full(ue.Paths.project_dir()))
HDA = Path(__file__).resolve().parents[2] / "Houdini/GenesisLayoutV5.hdalc"
WORK = ROOT / "Saved/GenesisHoudini" / str(os.getpid())
PLAN = Path(os.environ["LOCALAPPDATA"]) / "GenesisStudio" / str(os.getpid()) / "plan.json"
ASSET = f"/Game/Genesis/Houdini/{HDA.stem}"
MATERIAL_FOLDER = "/Game/Genesis/Houdini/RoadMaterials"
ROLE_NAMES = {"road": "RoadSurface", "curb": "Curb", "walk": "Sidewalk"}


def mesh_outputs(wrapper):
    result = []
    for i in range(wrapper.get_num_outputs()):
        for ident in wrapper.get_output_identifiers_at(i) or []:
            obj = wrapper.get_output_object_at(i, ident)
            if isinstance(obj, ue.StaticMesh) and obj not in result and obj.get_num_triangles(0) > 0:
                result.append(obj)
    return result


class Backend:
    def __init__(self):
        self.enabled = True
        self.world = None
        self.marker = None
        self.file_time = None
        self.due = None
        self.pending = None
        self.active = None
        self.hidden = set()
        self.token = None
        self.last_digest = None
        self.completed = 0
        self.stats = {}
        self.last_error = ""
        self.poll_at = 0
        self.in_tick = False
        self.edit_sources = False
        self.status = "idle"

    def note(self, state, message):
        self.status = state
        WORK.mkdir(parents=True, exist_ok=True)
        temporary = WORK / "status.tmp"
        temporary.write_text(json.dumps({"state": state, "message": message, **self.stats}), encoding="utf-8")
        temporary.replace(WORK / "status.json")
        ue.log("Genesis Houdini: " + message)

    @staticmethod
    def actor_id(actor):
        guid = actor.get_editor_property("feature_id")
        return "".join(f"{guid.get_editor_property(part) & 0xffffffff:08x}" for part in "abcd")

    def update_visibility(self, restore=False):
        if not self.hidden:
            return
        actors = ue.get_editor_subsystem(ue.EditorActorSubsystem)
        for actor in actors.get_all_level_actors():
            if isinstance(actor, ue.GenesisPlanFeature) and self.actor_id(actor) in self.hidden:
                component = actor.get_editor_property("blockout")
                component.set_visibility(restore and actor.get_editor_property("show_volume"))

    def discard(self, job):
        if not job:
            return
        if job.get("wrapper"):
            job["wrapper"].delete_instantiated_asset()
        if job.get("path"):
            job["path"].unlink(missing_ok=True)

    def clear(self, same_world=True):
        if same_world:
            self.update_visibility(restore=True)
            self.discard(self.pending)
            self.discard(self.active)
        self.pending = self.active = None
        self.hidden.clear()
        self.last_digest = None

    def toggle(self):
        self.enabled = not self.enabled
        if self.enabled:
            self.request()
            self.note("queued", "Automatic Cook enabled.")
        else:
            self.clear()
            self.due = None
            self.note("off", "Native Genesis preview enabled.")

    def toggle_source_edit(self):
        self.edit_sources = not self.edit_sources
        if self.active:
            actor = self.active["wrapper"].get_houdini_asset_actor()
            actor.set_is_temporarily_hidden_in_editor(self.edit_sources)
            self.update_visibility(restore=self.edit_sources)
        self.note("ready", "Source spline editing enabled." if self.edit_sources else "Houdini preview enabled.")

    def default_road_materials(self):
        defaults = {}
        for role, name in ROLE_NAMES.items():
            path = f"{MATERIAL_FOLDER}/{name}"
            if not ue.EditorAssetLibrary.does_asset_exist(path):
                parent = ue.load_asset("/Engine/EngineDebugMaterials/VertexColorMaterial")
                tools = ue.AssetToolsHelpers.get_asset_tools()
                instance = tools.create_asset(name, MATERIAL_FOLDER, ue.MaterialInstanceConstant,
                                              ue.MaterialInstanceConstantFactoryNew())
                ue.MaterialEditingLibrary.set_material_instance_parent(instance, parent)
                ue.EditorAssetLibrary.save_loaded_asset(instance)
            defaults[role] = f"{path}.{name}"
        return defaults

    def add_road_profiles(self, layout):
        roads = {item["id"].replace("-", "").lower(): item for item in layout["items"] if item["road"]}
        if not roads:
            return False
        defaults = self.default_road_materials()
        resolved = {}
        changed = False
        subsystem = ue.get_editor_subsystem(ue.EditorActorSubsystem)
        for actor in subsystem.get_all_level_actors():
            if not isinstance(actor, ue.GenesisPlanFeature):
                continue
            item = roads.get(self.actor_id(actor))
            if not item:
                continue
            data = json.loads(actor.get_editor_property("planning_data") or "{}")
            section = data.get("section") or {}
            materials = defaults.copy()
            for role in ROLE_NAMES:
                path = (section.get(role + "Material") or "").strip()
                if not path:
                    continue
                if path not in resolved:
                    asset = ue.load_asset(path)
                    resolved[path] = asset.get_path_name() if isinstance(asset, ue.MaterialInterface) else None
                    if not resolved[path]:
                        ue.log_warning(f"Genesis material is unavailable: {path}")
                if resolved[path]:
                    materials[role] = resolved[path]
            item["materials"] = materials
            changed = True
            if not (section.get("plantL") or section.get("plantR")):
                continue
            path = actor.get_editor_property("path")
            stations = []
            count = path.get_number_of_spline_points()
            for segment in range(count-1):
                for i in range(10):
                    point = path.get_location_at_spline_input_key(segment+i/10, ue.SplineCoordinateSpace.WORLD)
                    stations.append([point.x/100, point.y/100])
            point = path.get_location_at_spline_point(count-1, ue.SplineCoordinateSpace.WORLD)
            stations.append([point.x/100, point.y/100])
            item["planting"] = {"settings": section, "stations": stations, "spacing": data.get("spacing", 800)/100}
            changed = True
        return changed

    def request(self):
        self.due = time.monotonic() + 0.6

    def find_asset(self):
        asset = ue.load_asset(ASSET) if ue.EditorAssetLibrary.does_asset_exist(ASSET) else None
        if asset:
            return asset
        task = ue.AssetImportTask()
        for key, value in {"filename": str(HDA), "destination_path": "/Game/Genesis/Houdini",
                           "destination_name": HDA.stem, "automated": True, "save": True}.items():
            task.set_editor_property(key, value)
        ue.AssetToolsHelpers.get_asset_tools().import_asset_tasks([task])
        assets = [obj for obj in task.get_objects() if isinstance(obj, ue.HoudiniAsset)]
        if len(assets) != 1:
            raise RuntimeError("Could not import the Genesis Houdini asset.")
        return assets[0]

    def start(self):
        WORK.mkdir(parents=True, exist_ok=True)
        path = WORK / (uuid.uuid4().hex + ".json")
        self.last_error = ""
        try:
            digest = ue.GenesisLibrary.export_houdini_layout(str(path))
            if not digest:
                raise RuntimeError("Could not export the active Genesis plan.")
            if digest == self.last_digest:
                path.unlink(missing_ok=True)
                return
            layout = json.loads(path.read_text(encoding="utf-8"))
            if not layout["items"]:
                self.clear()
                path.unlink(missing_ok=True)
                self.note("idle", "No visible roads or buildings to Cook.")
                return

            if self.add_road_profiles(layout):
                path.write_text(json.dumps(layout, separators=(",",":")), encoding="utf-8")

            api = ue.HoudiniPublicAPIBlueprintLib.get_api()
            asset = self.find_asset()
            if not api:
                raise RuntimeError("Houdini Engine Public API unavailable.")
            if not api.is_session_valid():
                api.create_session()
            if not api.is_session_valid():
                raise RuntimeError("Houdini Engine session did not initialize.")
            editor = ue.get_editor_subsystem(ue.EditorActorSubsystem)
            previous_selection = editor.get_selected_level_actors()
            wrapper = api.instantiate_asset(asset, ue.Transform(), enable_auto_cook=True)
            if not wrapper:
                raise RuntimeError("Could not instantiate Genesis Layout.")
            actor = wrapper.get_houdini_asset_actor()
            actor.set_actor_label("Genesis Houdini Preview")
            actor.set_is_temporarily_hidden_in_editor(True)
            if actor in editor.get_selected_level_actors():
                editor.set_selected_level_actors(previous_selection)
            job = {"wrapper": wrapper, "path": path, "digest": digest, "world": self.world,
                   "token": self.token, "done": False, "error": "", "started": time.monotonic(),
                   "ids": {i["id"].replace("-", "").lower() for i in layout["items"]},
                   "roads": sum(i["road"] for i in layout["items"]),
                   "buildings": sum(not i["road"] for i in layout["items"])}
            self.pending = job

            def set_layout(source):
                if not source.set_string_parameter_value("layout", path.as_posix()):
                    job["error"] = "Could not set the Genesis layout input."

            def after_cook(source, ok):
                if not ok:
                    job["error"] = "Houdini Cook failed. See the Unreal Output Log."

            def after_output(source):
                job["done"] = True

            job["delegates"] = (set_layout, after_cook, after_output)
            wrapper.on_pre_instantiation_delegate.add_callable(set_layout)
            wrapper.on_post_cook_delegate.add_callable(after_cook)
            wrapper.on_post_processing_delegate.add_callable(after_output)
            self.note("cooking", f"Cooking {job['roads']} roads and {job['buildings']} buildings.")
        except Exception:
            if self.pending is None:
                path.unlink(missing_ok=True)
            raise

    def publish(self, job):
        meshes = mesh_outputs(job["wrapper"])
        if not meshes:
            raise RuntimeError("Houdini returned no mesh. Existing preview kept.")
        self.update_visibility(restore=True)
        self.discard(self.active)
        preview = job["wrapper"].get_houdini_asset_actor()
        editor = ue.get_editor_subsystem(ue.EditorActorSubsystem)
        selection = editor.get_selected_level_actors()
        if preview in selection:
            editor.set_selected_level_actors([actor for actor in selection if actor != preview])
        preview.set_is_temporarily_hidden_in_editor(self.edit_sources)
        self.active = job
        self.hidden = job["ids"]
        self.update_visibility(restore=self.edit_sources)
        self.last_digest = job["digest"]
        self.completed += 1
        self.stats = {"roads": job["roads"], "buildings": job["buildings"],
                      "triangles": sum(m.get_num_triangles(0) for m in meshes),
                      "cook_ms": round(1000 * (time.monotonic() - job["started"])),
                      "completed": self.completed}
        self.note("ready", f"Cook {self.completed} complete | {self.stats}")

    def bake(self):
        if not self.active:
            raise RuntimeError("No current Genesis Houdini result to bake.")
        wrapper = self.active["wrapper"]
        if not wrapper.set_bake_folder(ue.DirectoryPath(path="/Game/Genesis/Houdini/Baked")):
            raise RuntimeError("Could not set bake folder.")
        if not wrapper.bake_all_outputs() or not wrapper.get_baked_output_actors():
            raise RuntimeError("Bake failed.")
        self.note("ready", "Baked meshes into /Game/Genesis/Houdini/Baked. Save the level.")
        return wrapper.get_baked_output_actors()

    def tick(self, dt):
        if self.in_tick:
            return
        self.in_tick = True
        try:
            self.poll()
        finally:
            self.in_tick = False

    def poll(self):
        now = time.monotonic()
        if now < self.poll_at:
            return
        self.poll_at = now + .25
        try:
            world = ue.get_editor_subsystem(ue.UnrealEditorSubsystem).get_editor_world()
            if not world or ue.get_editor_subsystem(ue.UnrealEditorSubsystem).get_game_world():
                return
            name = world.get_path_name().rsplit(".", 1)[0]
            if name != self.world:
                self.world = name
                self.clear(same_world=False)
                self.marker = self.file_time = None

            if not self.enabled and not self.pending and self.due is None:
                return

            if self.enabled and PLAN.is_file():
                stamp = PLAN.stat().st_mtime_ns
                if stamp != self.file_time:
                    plan = json.loads(PLAN.read_text(encoding="utf-8"))
                    self.file_time = stamp
                    rev = plan.get("rev")
                    if plan.get("map") == name and rev and rev != self.marker:
                        self.marker = rev
                        self.token = rev
                        self.request()

            if self.active:
                source = self.active["wrapper"].get_houdini_asset_actor()
                editor = ue.get_editor_subsystem(ue.EditorActorSubsystem)
                selected = editor.get_selected_level_actors()
                if not self.edit_sources and source in selected:
                    # Restore individual, pickable source actors when the generated preview is picked.
                    editor.set_selected_level_actors([actor for actor in selected if actor != source])
                    self.toggle_source_edit()
                self.update_visibility(restore=self.edit_sources)
            if self.pending:
                job = self.pending
                if not (job["done"] or job["error"] or now - job["started"] > 75):
                    return
                self.pending = None
                if job["error"] or not job["done"]:
                    self.discard(job)
                    self.last_error = job["error"] or "Cook timed out."
                    self.note("error", self.last_error)
                elif job["token"] != self.token:
                    self.discard(job)
                else:
                    try:
                        self.publish(job)
                    except Exception:
                        self.discard(job)
                        raise
            if self.due is not None and now >= self.due:
                self.due = None
                self.start()
        except (FileNotFoundError, json.JSONDecodeError):
            # The Studio exchange can be atomically replaced while the editor is reading it.
            return
        except Exception as error:
            self.last_error = str(error)
            self.note("error", self.last_error)


backend = Backend()


def startup():
    global _tick_handle
    _tick_handle = ue.register_slate_post_tick_callback(backend.tick)
    menu = ue.ToolMenus.get().extend_menu("LevelEditor.MainMenu.Tools")
    for identifier, label, action in (
        ("GenesisHoudiniCook", "Genesis â€” Cook city with Houdini", "backend.request()"),
        ("GenesisHoudiniToggle", "Genesis â€” Toggle automatic Houdini Cook", "backend.toggle()"),
        ("GenesisHoudiniSources", "Genesis — Edit road splines / Houdini preview", "backend.toggle_source_edit()"),
        ("GenesisHoudiniBake", "Genesis â€” Bake current Houdini city", "backend.bake()"),
    ):
        entry = ue.ToolMenuEntry(name=identifier, type=ue.MultiBlockType.MENU_ENTRY)
        entry.set_label(label)
        entry.set_string_command(ue.ToolMenuStringCommandType.PYTHON, "",
                                 f"import genesis_houdini; genesis_houdini.{action}")
        menu.add_menu_entry("Genesis", entry)
    ue.ToolMenus.get().refresh_all_widgets()
