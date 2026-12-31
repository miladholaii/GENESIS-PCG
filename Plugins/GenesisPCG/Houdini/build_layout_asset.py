"""Author the editor HDA with SideFX hython."""
import argparse
from pathlib import Path
import hou


def build(target):
    target = Path(target).resolve()
    target.parent.mkdir(parents=True, exist_ok=True)
    obj = hou.node("/obj").createNode("geo", "Genesis", run_init_scripts=False)
    subnet = obj.createNode("subnet", "GenesisLayout")
    code = Path(__file__).with_name("layout_sop.py").read_text(encoding="utf-8")
    roads = subnet.createNode("python", "ASSEMBLE_ROAD_BANDS")
    pads = subnet.createNode("python", "ASSEMBLE_FOOTPRINTS")
    for node, roads_only in ((roads, True), (pads, False)):
        node.parm("python").set(f"ROADS_ONLY = {roads_only!r}\n" + code)
    extrude = subnet.createNode("polyextrude::2.0", "EXTRUDE_BUILDINGS")
    extrude.setInput(0, pads)
    extrude.parm("dist").set(1)
    extrude.parm("uselocalzscaleattrib").set(True)
    extrude.parm("localzscaleattrib").set("genesis_height")
    extrude.parm("outputback").set(True)
    merged = subnet.createNode("merge", "CITY_GEOMETRY")
    merged.setInput(0, roads)
    merged.setInput(1, extrude)
    out = subnet.createNode("output", "OUT")
    out.setInput(0, merged)
    out.setDisplayFlag(True)
    out.setRenderFlag(True)
    subnet.layoutChildren()

    asset = subnet.createDigitalAsset(
        name="genesis_layout::1.0", hda_file_name=target.as_posix(),
        description="Genesis City Layout", min_num_inputs=0, max_num_inputs=0,
    )
    definition = asset.type().definition()
    template = definition.parmTemplateGroup()
    template.append(hou.StringParmTemplate("layout", "Genesis plan exchange", 1,
                                             string_type=hou.stringParmType.FileReference))
    definition.setParmTemplateGroup(template)
    asset.matchCurrentDefinition()
    print(f"Genesis layout asset authored: {target}")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("target")
    build(cli.parse_args().target)
