include_guard(GLOBAL)

function(parergon_macos_file_type path output_variable)
    execute_process(COMMAND /usr/bin/file -b "${path}"
        OUTPUT_VARIABLE file_type RESULT_VARIABLE file_result)
    if(NOT file_result STREQUAL "0")
        message(FATAL_ERROR "Cannot inspect packaged file: ${path}.")
    endif()
    set(${output_variable} "${file_type}" PARENT_SCOPE)
endfunction()

function(parergon_macos_stage_bundle stage bundle info_plist)
    set(contents "${bundle}/Contents")
    set(payload "${contents}/Resources/payload")
    if(NOT EXISTS "${stage}/Parergon" OR IS_DIRECTORY "${stage}/Parergon")
        message(FATAL_ERROR "The macOS publication must include the Parergon app host.")
    endif()
    parergon_macos_file_type("${stage}/Parergon" host_type)
    if(NOT host_type MATCHES "^Mach-O")
        message(FATAL_ERROR "The macOS Parergon app host must be a Mach-O executable.")
    endif()

    file(MAKE_DIRECTORY "${contents}/MacOS" "${payload}")
    file(GLOB entries RELATIVE "${stage}" "${stage}/*")
    foreach(entry IN LISTS entries)
        set(path "${stage}/${entry}")
        set(is_native FALSE)
        if(NOT IS_DIRECTORY "${path}")
            parergon_macos_file_type("${path}" file_type)
            if(file_type MATCHES "^Mach-O")
                set(is_native TRUE)
            endif()
        endif()
        if(is_native)
            file(COPY "${path}" DESTINATION "${contents}/MacOS")
            # .NET may resolve a managed assembly alias to its resource directory.
            file(CREATE_LINK "../../MacOS/${entry}"
                "${payload}/${entry}" SYMBOLIC)
        else()
            # Keep resources out of nested-code locations. Relative aliases retain
            # the published layout expected by .NET and application asset lookup.
            file(COPY "${path}" DESTINATION "${payload}")
            file(CREATE_LINK "../Resources/payload/${entry}"
                "${contents}/MacOS/${entry}" SYMBOLIC)
        endif()
    endforeach()
    file(COPY "${info_plist}" DESTINATION "${contents}")
endfunction()

function(parergon_macos_sign_bundle bundle architecture identity entitlements)
    set(contents "${bundle}/Contents")
    set(main_executable "${contents}/MacOS/Parergon")
    if(NOT EXISTS "${main_executable}" OR IS_SYMLINK "${main_executable}")
        message(FATAL_ERROR "The macOS bundle must contain a real Parergon app host.")
    endif()
    parergon_macos_file_type("${main_executable}" host_type)
    if(NOT host_type MATCHES "^Mach-O")
        message(FATAL_ERROR "The bundled Parergon app host must be a Mach-O executable.")
    endif()

    file(GLOB_RECURSE files LIST_DIRECTORIES FALSE "${contents}/*")
    foreach(path IN LISTS files)
        if(IS_SYMLINK "${path}")
            continue()
        endif()
        parergon_macos_file_type("${path}" file_type)
        if(file_type MATCHES "^Mach-O")
            # lipo treats every argument after -verify_arch as an architecture.
            parergon_package_run("${lipo}" "${path}" -verify_arch "${architecture}")
            if(NOT path STREQUAL main_executable)
                parergon_package_run("${codesign}" --force --sign "${identity}" ${ARGN} "${path}")
            endif()
        endif()
    endforeach()

    # Signing the main executable also seals its bundle. Sign the outer bundle
    # only after all embedded native code, and grant JIT entitlements only here.
    parergon_package_run("${codesign}" --force --sign "${identity}" ${ARGN}
        --entitlements "${entitlements}" "${bundle}")
    parergon_package_run("${codesign}" --verify --deep --strict "${bundle}")
endfunction()
