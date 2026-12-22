cmake_minimum_required(VERSION 3.25)

if(NOT PARERGON_PACKAGE_CONFIG OR NOT EXISTS "${PARERGON_PACKAGE_CONFIG}")
    message(FATAL_ERROR "A generated PARERGON_PACKAGE_CONFIG file is required.")
endif()
include("${PARERGON_PACKAGE_CONFIG}")

function(parergon_package_run)
    execute_process(COMMAND ${ARGV} RESULT_VARIABLE result)
    if(NOT result STREQUAL "0")
        message(FATAL_ERROR "Packaging command failed: ${ARGV0} (${result}).")
    endif()
endfunction()

function(parergon_validate_samples_inventory samples_dir result_files)
    set(manifest_path "${samples_dir}/samples.json")
    if(NOT EXISTS "${manifest_path}" OR IS_DIRECTORY "${manifest_path}")
        message(FATAL_ERROR "Published samples manifest is missing: ${manifest_path}. Build parergon_publish first.")
    endif()
    file(READ "${manifest_path}" manifest)
    string(JSON version ERROR_VARIABLE err GET "${manifest}" version)
    string(JSON version_type ERROR_VARIABLE type_err TYPE "${manifest}" version)
    if(err OR type_err OR NOT version_type STREQUAL "NUMBER" OR NOT version EQUAL 1)
        message(FATAL_ERROR "Sample manifest must declare version 1: ${manifest_path}")
    endif()
    string(JSON default_sample ERROR_VARIABLE err GET "${manifest}" defaultSample)
    string(JSON default_type ERROR_VARIABLE type_err TYPE "${manifest}" defaultSample)
    if(err OR type_err OR NOT default_type STREQUAL "STRING" OR NOT default_sample)
        message(FATAL_ERROR "Sample manifest must declare a defaultSample: ${manifest_path}")
    endif()
    string(JSON samples_type ERROR_VARIABLE err TYPE "${manifest}" samples)
    if(err OR NOT samples_type STREQUAL "OBJECT")
        message(FATAL_ERROR "Sample manifest must contain a samples object: ${manifest_path}")
    endif()
    string(JSON sample_count LENGTH "${manifest}" samples)
    if(sample_count LESS 1)
        message(FATAL_ERROR "Sample manifest must register at least one sample: ${manifest_path}")
    endif()
    set(default_found FALSE)
    set(files)
    math(EXPR last_index "${sample_count} - 1")
    foreach(index RANGE 0 ${last_index})
        string(JSON id MEMBER "${manifest}" samples ${index})
        if(id STREQUAL default_sample)
            set(default_found TRUE)
        endif()
        string(JSON file_name ERROR_VARIABLE file_err GET "${manifest}" samples "${id}" file)
        if(file_err OR NOT file_name OR IS_ABSOLUTE "${file_name}"
                OR file_name MATCHES "(^|/)\\.\\.(/|$)" OR file_name MATCHES "\\\\|:"
                OR NOT file_name MATCHES "\\.[Pp][Nn][Gg]$")
            message(FATAL_ERROR "Invalid sample PNG path for '${id}': ${file_name}")
        endif()
        set(sample_path "${samples_dir}/${file_name}")
        if(NOT EXISTS "${sample_path}" OR IS_DIRECTORY "${sample_path}" OR IS_SYMLINK "${sample_path}")
            message(FATAL_ERROR "Published sample PNG is missing or invalid: ${sample_path}")
        endif()
        file(READ "${sample_path}" header LIMIT 8 HEX)
        if(NOT header STREQUAL "89504e470d0a1a0a")
            message(FATAL_ERROR "Published sample is not a valid PNG: ${sample_path}")
        endif()
        list(APPEND files "${file_name}")
    endforeach()
    if(NOT default_found)
        message(FATAL_ERROR "Sample manifest defaultSample '${default_sample}' was not found in samples.")
    endif()
    list(REMOVE_DUPLICATES files)
    set(${result_files} "${files}" PARENT_SCOPE)
endfunction()

function(parergon_package_runtime_spec runtime out_executable out_native_files out_exiftool_files)
    if(runtime STREQUAL "win-x64")
        set(executable Parergon.exe)
        set(native_files
            native/watermark_renderer.dll
            native/watermark_text_measurement.dll
            tools/parergon-updater.exe)
        set(exiftool_files
            tools/exiftool-13.59/win_x64/exiftool.exe
            tools/exiftool-13.59/win_x64/exiftool_files/LICENSE
            tools/exiftool-13.59/win_x64/exiftool_files/Licenses_Strawberry_Perl.zip)
    elseif(runtime MATCHES "^osx-(arm64|x64)$")
        set(executable Parergon)
        set(native_files
            native/libwatermark_renderer.dylib
            native/libwatermark_text_measurement.dylib
            tools/parergon-updater)
        set(exiftool_files
            tools/exiftool-13.59/perl/exiftool.pl
            tools/exiftool-13.59/perl/lib/Image/ExifTool.pm
            tools/exiftool-13.59/perl/lib/File/RandomAccess.pm
            tools/exiftool-13.59/perl/LICENSE)
    elseif(runtime MATCHES "^linux-(x64|arm64)$")
        set(executable Parergon)
        set(native_files
            native/libwatermark_renderer.so
            native/libwatermark_text_measurement.so
            tools/parergon-updater)
        set(exiftool_files
            tools/exiftool-13.59/perl/exiftool.pl
            tools/exiftool-13.59/perl/lib/Image/ExifTool.pm
            tools/exiftool-13.59/perl/lib/File/RandomAccess.pm
            tools/exiftool-13.59/perl/LICENSE)
    else()
        message(FATAL_ERROR "Unsupported packaging runtime identifier: ${runtime}.")
    endif()
    set(${out_executable} "${executable}" PARENT_SCOPE)
    set(${out_native_files} "${native_files}" PARENT_SCOPE)
    set(${out_exiftool_files} "${exiftool_files}" PARENT_SCOPE)
endfunction()

function(parergon_package_stage output_variable)
    foreach(variable IN ITEMS SOURCE INPUT MANIFEST RUNTIMECONFIG WORK_ROOT OUTPUT VERSION RUNTIME)
        if(NOT PARERGON_PACKAGE_${variable})
            message(FATAL_ERROR "PARERGON_PACKAGE_${variable} is required.")
        endif()
    endforeach()
    set(required_files
        templates/minimal/template.json
        templates/classic_camera/template.json
        assets/fonts/fonts.json
        assets/logos/logos.json
        assets/samples/samples.json
        assets/connectors/cross.svg
    )
    file(GLOB bundled_entries RELATIVE "${PARERGON_PACKAGE_SOURCE}"
        "${PARERGON_PACKAGE_SOURCE}/templates/*/template.json")
    if(NOT bundled_entries)
        message(FATAL_ERROR "No bundled templates found under: ${PARERGON_PACKAGE_SOURCE}/templates")
    endif()
    set(bundled_preview_files)
    foreach(entry IN LISTS bundled_entries)
        get_filename_component(template_dir "${entry}" DIRECTORY)
        list(APPEND required_files "${entry}")
        list(APPEND bundled_preview_files "${template_dir}/preview.png")
    endforeach()
    parergon_package_runtime_spec("${PARERGON_PACKAGE_RUNTIME}" executable_file native_files exiftool_files)
    list(APPEND required_files "${executable_file}" ${native_files} ${exiftool_files})
    foreach(path IN LISTS required_files)
        if(NOT EXISTS "${PARERGON_PACKAGE_INPUT}/${path}")
            message(FATAL_ERROR "Published application is incomplete: ${path}. Build parergon_publish first.")
        endif()
    endforeach()
    if(NOT EXISTS "${PARERGON_PACKAGE_RUNTIMECONFIG}" OR IS_DIRECTORY "${PARERGON_PACKAGE_RUNTIMECONFIG}")
        message(FATAL_ERROR "The .NET publish runtimeconfig metadata is missing: ${PARERGON_PACKAGE_RUNTIMECONFIG}. Build parergon_publish first.")
    endif()
    file(READ "${PARERGON_PACKAGE_RUNTIMECONFIG}" runtime_config)
    string(JSON framework_type ERROR_VARIABLE framework_error
        TYPE "${runtime_config}" runtimeOptions includedFrameworks)
    if(framework_error OR NOT framework_type STREQUAL "ARRAY")
        message(FATAL_ERROR "The installer input must be a self-contained .NET publication.")
    endif()
    string(JSON framework_count LENGTH "${runtime_config}" runtimeOptions includedFrameworks)
    if(framework_count LESS 1)
        message(FATAL_ERROR "The installer input must be a self-contained .NET publication.")
    endif()

    foreach(preview_rel IN LISTS bundled_preview_files)
        set(preview_abs "${PARERGON_PACKAGE_INPUT}/${preview_rel}")
        if(NOT EXISTS "${preview_abs}" OR IS_DIRECTORY "${preview_abs}" OR IS_SYMLINK "${preview_abs}")
            message(FATAL_ERROR "Published template preview is missing or invalid: ${preview_abs}. Build parergon_publish first.")
        endif()
        file(READ "${preview_abs}" header LIMIT 8 HEX)
        if(NOT header STREQUAL "89504e470d0a1a0a")
            message(FATAL_ERROR "Published template preview is not a valid PNG: ${preview_abs}")
        endif()
    endforeach()

    if(NOT EXISTS "${PARERGON_PACKAGE_MANIFEST}")
        message(FATAL_ERROR "The current .NET publish manifest is missing. Build parergon_publish first.")
    endif()
    file(STRINGS "${PARERGON_PACKAGE_MANIFEST}" published_files ENCODING UTF-8)
    foreach(path IN LISTS published_files)
        string(REPLACE "\\" "/" normalized_path "${path}")
        string(TOLOWER "${normalized_path}" lowered_path)
        if(lowered_path MATCHES "^templates-v8/|^fixtures/legacy_templates/|^assets/template-previews/")
            message(FATAL_ERROR "The publication contains retired template data: ${path}")
        endif()
        if(normalized_path MATCHES "^Assets/")
            message(FATAL_ERROR "The publication contains uppercase Assets/ path instead of lowercase assets/: ${path}")
        endif()
        if(lowered_path MATCHES "\\.pdb$")
            message(FATAL_ERROR "The publication must not include debug symbols (.pdb): ${path}")
        endif()
        if(lowered_path MATCHES "(^|/)createdump(\\.exe)?$"
                OR lowered_path MATCHES "(^|/)microsoft\\.diasymreader\\.native\\."
                OR lowered_path MATCHES "^parergon\\.(deps|runtimeconfig)\\.json$"
                OR lowered_path STREQUAL "config/defaults.json")
            message(FATAL_ERROR "The publication contains disallowed runtime or diagnostic file: ${path}")
        endif()
        if(lowered_path MATCHES "^assets/fonts/.*\\.md$"
                OR lowered_path STREQUAL "assets/fonts/notosansmath-ofl.txt"
                OR lowered_path STREQUAL "assets/logos/logos.schema.json")
            message(FATAL_ERROR "The publication contains non-runtime asset documentation or schema: ${path}")
        endif()
        if(lowered_path MATCHES "^tools/exiftool-[^/]+/.*(\\.pod$|/geolocation\\.(dat|pm)$|/lang/|/write[^/]*\\.pl$|/htmldump\\.pm$|/taglookup\\.pm$|/buildtaglookup\\.pm$)")
            message(FATAL_ERROR "The publication contains pruned ExifTool file: ${path}")
        endif()
    endforeach()
    list(APPEND published_files ${native_files})
    parergon_validate_samples_inventory("${PARERGON_PACKAGE_INPUT}/assets/samples" sample_files)
    foreach(path IN LISTS published_files)
        string(REPLACE "\\" "/" sample_path "${path}")
        if(sample_path MATCHES "^assets/samples/")
            string(REGEX REPLACE "^assets/samples/" "" sample_file "${sample_path}")
            if(NOT sample_file STREQUAL "samples.json" AND NOT sample_file IN_LIST sample_files)
                message(FATAL_ERROR "The publication contains an unregistered sample asset: ${path}")
            endif()
        endif()
    endforeach()
    foreach(sample_file IN LISTS sample_files)
        list(APPEND published_files "assets/samples/${sample_file}")
    endforeach()
    foreach(preview_rel IN LISTS bundled_preview_files)
        list(APPEND published_files "${preview_rel}")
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
        app/Assets/Fonts/NotoSansSC/LICENSE.txt
        app/Assets/Fonts/SourceSerif4/LICENSE.txt
        app/Assets/Fonts/NotoSerifSC/LICENSE.txt
        assets/fonts/NotoSansMath-OFL.txt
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

    # 生成受管文件清单，供便携包更新器在覆盖新版本后精准清理旧版本废弃文件。
    file(GLOB_RECURSE staged_manifest_files RELATIVE "${stage}" LIST_DIRECTORIES FALSE "${stage}/*")
    set(package_manifest_entries "tools/package-manifest.txt")
    foreach(staged_path IN LISTS staged_manifest_files)
        string(REPLACE "\\" "/" staged_path "${staged_path}")
        list(APPEND package_manifest_entries "${staged_path}")
    endforeach()
    list(REMOVE_DUPLICATES package_manifest_entries)
    list(SORT package_manifest_entries)
    string(REPLACE ";" "\n" package_manifest_content "${package_manifest_entries}")
    file(MAKE_DIRECTORY "${stage}/tools")
    file(WRITE "${stage}/tools/package-manifest.txt" "${package_manifest_content}\n")

    set(${output_variable} "${stage}" PARENT_SCOPE)
endfunction()

function(parergon_package_checksum path)
    file(SHA256 "${path}" digest)
    get_filename_component(filename "${path}" NAME)
    file(WRITE "${path}.sha256" "${digest}  ${filename}\n")
    message(STATUS "Installer: ${path}")
endfunction()
