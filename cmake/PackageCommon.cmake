cmake_minimum_required(VERSION 3.25)

if(NOT PARERGON_PACKAGE_CONFIG OR NOT EXISTS "${PARERGON_PACKAGE_CONFIG}")
    message(FATAL_ERROR "A generated PARERGON_PACKAGE_CONFIG file is required.")
endif()
include("${PARERGON_PACKAGE_CONFIG}")
include("${CMAKE_CURRENT_LIST_DIR}/TemplatePreviewCache.cmake")

function(parergon_package_run)
    execute_process(COMMAND ${ARGV} RESULT_VARIABLE result)
    if(NOT result STREQUAL "0")
        message(FATAL_ERROR "Packaging command failed: ${ARGV0} (${result}).")
    endif()
endfunction()

function(parergon_package_stage output_variable)
    foreach(variable IN ITEMS SOURCE INPUT MANIFEST WORK_ROOT OUTPUT VERSION RUNTIME)
        if(NOT PARERGON_PACKAGE_${variable})
            message(FATAL_ERROR "PARERGON_PACKAGE_${variable} is required.")
        endif()
    endforeach()
    set(required_files
        Parergon.dll Parergon.deps.json Parergon.runtimeconfig.json
        templates/minimal/template.json
        templates/classic_camera/entry.json
        templates/classic_camera/template.json
        templates/classic_camera/capabilities.json
        config/defaults.json
        assets/fonts/fonts.json assets/logos/logos.json assets/icons/icons.json
        assets/template-previews/library-previews.json
    )
    file(GLOB bundled_entries RELATIVE "${PARERGON_PACKAGE_SOURCE}"
        "${PARERGON_PACKAGE_SOURCE}/templates/*/entry.json")
    foreach(entry IN LISTS bundled_entries)
        get_filename_component(template_directory "${entry}" DIRECTORY)
        list(APPEND required_files "${entry}" "${template_directory}/template.json"
            "${template_directory}/capabilities.json")
    endforeach()
    if(PARERGON_PACKAGE_RUNTIME STREQUAL "win-x64")
        set(native_files watermark_renderer.dll watermark_text_measurement.dll)
        list(APPEND required_files Parergon.exe ${native_files}
            tools/exiftool-13.59/win_x64/exiftool.exe
            tools/exiftool-13.59/win_x64/exiftool_files/LICENSE)
    else()
        set(native_files libwatermark_renderer.dylib libwatermark_text_measurement.dylib)
        list(APPEND required_files Parergon ${native_files}
            tools/exiftool-13.59/perl/exiftool.pl
            tools/exiftool-13.59/perl/lib/Image/ExifTool.pm
            tools/exiftool-13.59/perl/lib/File/RandomAccess.pm
            tools/exiftool-13.59/perl/LICENSE)
    endif()
    foreach(path IN LISTS required_files)
        if(NOT EXISTS "${PARERGON_PACKAGE_INPUT}/${path}")
            message(FATAL_ERROR "Published application is incomplete: ${path}. Build parergon_publish first.")
        endif()
    endforeach()
    file(READ "${PARERGON_PACKAGE_INPUT}/Parergon.runtimeconfig.json" runtime_config)
    string(JSON framework_type ERROR_VARIABLE framework_error
        TYPE "${runtime_config}" runtimeOptions includedFrameworks)
    if(framework_error OR NOT framework_type STREQUAL "ARRAY")
        message(FATAL_ERROR "The installer input must be a self-contained .NET publication.")
    endif()
    string(JSON framework_count LENGTH "${runtime_config}" runtimeOptions includedFrameworks)
    if(framework_count LESS 1)
        message(FATAL_ERROR "The installer input must be a self-contained .NET publication.")
    endif()

    if(NOT EXISTS "${PARERGON_PACKAGE_MANIFEST}")
        message(FATAL_ERROR "The current .NET publish manifest is missing. Build parergon_publish first.")
    endif()
    file(STRINGS "${PARERGON_PACKAGE_MANIFEST}" published_files ENCODING UTF-8)
    foreach(path IN LISTS published_files)
        string(REPLACE "\\" "/" retired_path "${path}")
        string(TOLOWER "${retired_path}" retired_path)
        if(retired_path MATCHES "^templates-v8/|^fixtures/legacy_templates/|^assets/template-previews/(template-previews|previews)\\.json$|^assets/template-previews/(bury_frame|card_frame|classic_camera|impression_frame|minimal|overlay_frame)\\.png$")
            message(FATAL_ERROR "The publication contains retired template data: ${path}")
        endif()
    endforeach()
    list(APPEND published_files ${native_files})
    parergon_preview_output_inventory("${PARERGON_PACKAGE_INPUT}/assets/template-previews"
        preview_hash preview_files)
    if(NOT preview_hash)
        message(FATAL_ERROR "Published library previews are incomplete or invalid. Build parergon_publish first.")
    endif()
    foreach(path IN LISTS published_files)
        string(REPLACE "\\" "/" preview_path "${path}")
        if(preview_path MATCHES "^assets/template-previews/")
            string(REGEX REPLACE "^assets/template-previews/" "" preview_file "${preview_path}")
            if(NOT preview_file STREQUAL "library-previews.json" AND NOT preview_file IN_LIST preview_files)
                message(FATAL_ERROR "The publication contains an unregistered template preview asset: ${path}")
            endif()
        endif()
    endforeach()
    foreach(preview_file IN LISTS preview_files)
        list(APPEND published_files "assets/template-previews/${preview_file}")
    endforeach()

    # Copy only this publication's manifest into a fresh stage. Old files in
    # incremental output folders are excluded, and signing never changes input.
    file(MAKE_DIRECTORY "${PARERGON_PACKAGE_WORK_ROOT}" "${PARERGON_PACKAGE_OUTPUT}")
    file(LOCK "${PARERGON_PACKAGE_WORK_ROOT}/package.lock" GUARD PROCESS TIMEOUT 0)
    string(TIMESTAMP batch "%Y%m%dT%H%M%S" UTC)
    string(RANDOM LENGTH 8 ALPHABET 0123456789abcdef suffix)
    set(stage "${PARERGON_PACKAGE_WORK_ROOT}/${batch}-${suffix}/payload")
    file(MAKE_DIRECTORY "${stage}")
    list(REMOVE_DUPLICATES published_files)
    foreach(path IN LISTS published_files)
        string(REPLACE "\\" "/" path "${path}")
        if(IS_ABSOLUTE "${path}" OR path MATCHES "(^|/)\\.\\.(/|$)" OR NOT path)
            message(FATAL_ERROR "Invalid path in the publish manifest: ${path}.")
        endif()
        get_filename_component(directory "${path}" DIRECTORY)
        file(MAKE_DIRECTORY "${stage}/${directory}")
        file(COPY "${PARERGON_PACKAGE_INPUT}/${path}" DESTINATION "${stage}/${directory}")
    endforeach()
    foreach(path IN LISTS required_files)
        if(NOT EXISTS "${stage}/${path}")
            message(FATAL_ERROR "The current publish manifest does not include ${path}.")
        endif()
    endforeach()
    foreach(runtime_library IN LISTS PARERGON_PACKAGE_RUNTIME_LIBRARIES)
        file(COPY "${runtime_library}" DESTINATION "${stage}")
    endforeach()

    foreach(path IN ITEMS LICENSE THIRD_PARTY_NOTICES.md)
        file(COPY "${PARERGON_PACKAGE_SOURCE}/${path}" DESTINATION "${stage}")
    endforeach()
    set(license_files
        app/Assets/Fonts/Inter/LICENSE.txt
        third_party/json-3.12.0/LICENSE.MIT
        third_party/lunasvg-3.5.0/LICENSE
        third_party/lunasvg-3.5.0/plutovg/LICENSE
        third_party/lunasvg-3.5.0/plutovg/source/FTL.TXT
        third_party/freetype-2.13.3/docs/FTL.TXT
        third_party/harfbuzz-14.3.1/COPYING
        third_party/libjpeg-turbo-3.2.0/LICENSE.md
        third_party/libjpeg-turbo-3.2.0/README.ijg
        third_party/zlib-1.3.2/LICENSE
        third_party/libpng-1.6.58/LICENSE
        third_party/lcms2-2.19.1/LICENSE
    )
    foreach(path IN LISTS license_files)
        get_filename_component(directory "${path}" DIRECTORY)
        file(MAKE_DIRECTORY "${stage}/licenses/${directory}")
        file(COPY "${PARERGON_PACKAGE_SOURCE}/${path}" DESTINATION "${stage}/licenses/${directory}")
    endforeach()
    set(${output_variable} "${stage}" PARENT_SCOPE)
endfunction()

function(parergon_package_checksum path)
    file(SHA256 "${path}" digest)
    get_filename_component(filename "${path}" NAME)
    file(WRITE "${path}.sha256" "${digest}  ${filename}\n")
    message(STATUS "Installer: ${path}")
endfunction()
