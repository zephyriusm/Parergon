include_guard(GLOBAL)

function(parergon_linux_stage_deb_root stage deb_root control_file desktop_file source_root)
    if(NOT EXISTS "${stage}/Parergon" OR IS_DIRECTORY "${stage}/Parergon")
        message(FATAL_ERROR "The Linux publication must include the Parergon app host.")
    endif()
    if(NOT EXISTS "${control_file}" OR IS_DIRECTORY "${control_file}")
        message(FATAL_ERROR "The Debian control file is missing: ${control_file}.")
    endif()
    if(NOT EXISTS "${desktop_file}" OR IS_DIRECTORY "${desktop_file}")
        message(FATAL_ERROR "The desktop entry file is missing: ${desktop_file}.")
    endif()

    set(icon_png "${source_root}/branding/zephyrius_yuanjiao_logo.png")
    set(icon_svg "${source_root}/branding/zephyrius_yuanjiao_logo.svg")
    foreach(icon_file IN ITEMS "${icon_png}" "${icon_svg}")
        if(NOT EXISTS "${icon_file}" OR IS_DIRECTORY "${icon_file}")
            message(FATAL_ERROR "Required Linux application icon is missing: ${icon_file}.")
        endif()
    endforeach()

    set(debian_dir "${deb_root}/DEBIAN")
    set(install_root "${deb_root}/opt/parergon")
    set(bin_dir "${deb_root}/usr/bin")
    set(applications_dir "${deb_root}/usr/share/applications")
    set(icon_png_dir "${deb_root}/usr/share/icons/hicolor/512x512/apps")
    set(icon_svg_dir "${deb_root}/usr/share/icons/hicolor/scalable/apps")

    file(REMOVE_RECURSE "${deb_root}")
    file(MAKE_DIRECTORY
        "${debian_dir}"
        "${install_root}"
        "${bin_dir}"
        "${applications_dir}"
        "${icon_png_dir}"
        "${icon_svg_dir}")

    file(COPY "${stage}/" DESTINATION "${install_root}")
    file(CHMOD "${install_root}/Parergon" "${install_root}/tools/parergon-updater"
        PERMISSIONS OWNER_READ OWNER_WRITE OWNER_EXECUTE GROUP_READ GROUP_EXECUTE WORLD_READ WORLD_EXECUTE)

    file(COPY_FILE "${control_file}" "${debian_dir}/control")
    file(COPY_FILE "${desktop_file}" "${applications_dir}/parergon.desktop")
    file(COPY_FILE "${icon_png}" "${icon_png_dir}/parergon.png")
    file(COPY_FILE "${icon_svg}" "${icon_svg_dir}/parergon.svg")

    if(CMAKE_HOST_UNIX)
        file(CREATE_LINK "/opt/parergon/Parergon" "${bin_dir}/parergon" SYMBOLIC RESULT link_result)
        if(NOT link_result STREQUAL "0")
            message(FATAL_ERROR "Failed to create /usr/bin/parergon symlink: ${link_result}.")
        endif()
    endif()
endfunction()
