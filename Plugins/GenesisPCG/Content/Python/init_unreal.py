import unreal as u


def install_genesis():
    tools = u.ToolMenus.get()
    menu = tools.extend_menu('LevelEditor.MainMenu.Tools')
    for key,label in [('wall','Wall from settings'),('spline','Wall from selected spline'),('paving','Paving from PNG'),('both','Generate both')]:
        entry = u.ToolMenuEntry(name='Genesis_'+key,type=u.MultiBlockType.MENU_ENTRY)
        entry.set_label('Genesis | '+label)
        entry.set_string_command(u.ToolMenuStringCommandType.PYTHON,'',f'import genesis_editor; genesis_editor.generate("{key}")')
        menu.add_menu_entry('Genesis PCG',entry)
    tools.refresh_all_widgets()


if "-run=" not in u.SystemLibrary.get_command_line().lower():
    install_genesis()



if hasattr(u, "HoudiniPublicAPIBlueprintLib") and "-run=" not in u.SystemLibrary.get_command_line().lower():
    import genesis_houdini
    genesis_houdini.startup()
