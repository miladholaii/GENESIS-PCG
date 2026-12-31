import unreal as ue
import os, subprocess, time
from pathlib import Path
out=Path(ue.Paths.convert_relative_path_to_full(ue.Paths.project_saved_dir()))/"ToolbarQA"
assert "TerrainWorkQA" in ue.get_editor_subsystem(ue.UnrealEditorSubsystem).get_editor_world().get_name()
actors=ue.get_editor_subsystem(ue.EditorActorSubsystem)
land=next(a for a in actors.get_all_level_actors() if isinstance(a,ue.Landscape))
actors.set_selected_level_actors([land])
response=ue.GenesisLibrary.capture_work_area(ue.Vector2D(-150000,-100000),ue.Vector2D(150000,100000))
assert response.startswith("Captured "),response
proc=subprocess.Popen([str(out/"VerifyLevel.exe"),str(os.getpid()),"--verify","--level-tools",str(out/"level-ue.txt")],cwd=str(out))
start=time.monotonic()
def tick(delta):
    if proc.poll() is not None or time.monotonic()-start>175:
        ue.unregister_slate_post_tick_callback(handle)
        ue.EditorPythonScripting.set_keep_python_script_alive(False)
handle=ue.register_slate_post_tick_callback(tick)
ue.EditorPythonScripting.set_keep_python_script_alive(True)
