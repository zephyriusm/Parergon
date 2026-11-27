cmake_minimum_required(VERSION 3.25)

if(NOT PARERGON_TEST_SOURCE_DIR OR NOT PARERGON_TEST_BINARY_DIR)
    message(FATAL_ERROR "PARERGON_TEST_SOURCE_DIR and PARERGON_TEST_BINARY_DIR are required.")
endif()

string(RANDOM LENGTH 10 ALPHABET 0123456789abcdef batch)
set(test_root "${PARERGON_TEST_BINARY_DIR}/unified-template-staging-${batch}")
set(templates_copy "${test_root}/templates copy")
set(destination "${test_root}/templates stage")
file(MAKE_DIRECTORY "${templates_copy}")

# Copy bundled templates (each containing template.json and preview.png).
file(GLOB bundled_templates LIST_DIRECTORIES false
    "${PARERGON_TEST_SOURCE_DIR}/templates/*/template.json")
list(LENGTH bundled_templates template_count)
if(NOT template_count EQUAL 7)
    message(FATAL_ERROR "Expected 7 bundled templates, found ${template_count}.")
endif()
foreach(template_file IN LISTS bundled_templates)
    get_filename_component(template_dir "${template_file}" DIRECTORY)
    get_filename_component(template_name "${template_dir}" NAME)
    file(MAKE_DIRECTORY "${templates_copy}/${template_name}")
    file(COPY_FILE "${template_file}" "${templates_copy}/${template_name}/template.json")
    file(COPY_FILE "${template_dir}/preview.png" "${templates_copy}/${template_name}/preview.png")
endforeach()

set(preview_config "${test_root}/preview.cmake")
file(WRITE "${preview_config}"
    "set(PARERGON_PREVIEW_REPOSITORY [==[${PARERGON_TEST_SOURCE_DIR}]==])\n"
    "set(PARERGON_PREVIEW_TEMPLATES_DIR [==[${templates_copy}]==])\n"
    "set(PARERGON_PREVIEW_SAMPLES [==[${test_root}/absent-samples.json]==])\n"
    "set(PARERGON_PREVIEW_MANAGED_DIR [==[${test_root}/absent-managed]==])\n"
    "set(PARERGON_PREVIEW_RENDERER [==[${test_root}/absent-renderer]==])\n"
    "set(PARERGON_PREVIEW_TEXT_MEASUREMENT [==[${test_root}/absent-text]==])\n"
    "set(PARERGON_PREVIEW_DOTNET [==[dotnet]==])\n"
    "set(PARERGON_PREVIEW_RUNNER_ROOT [==[${test_root}/runner]==])\n")

# Complete self-contained previews skip runner assembly & dotnet execution.
execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${preview_config}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/EnsureTemplatePreviews.cmake"
    RESULT_VARIABLE ensure_result OUTPUT_VARIABLE ensure_output ERROR_VARIABLE ensure_error)
if(NOT ensure_result STREQUAL "0" OR NOT ensure_output MATCHES "Built-in template previews are ready")
    message(FATAL_ERROR "Complete self-contained previews must skip generation: ${ensure_output}${ensure_error}")
endif()

# SyncTemplatePreviews mirrors template.json + preview.png and prunes orphan templates/stray files.
file(MAKE_DIRECTORY "${destination}/orphan_template" "${destination}/minimal")
file(WRITE "${destination}/orphan_template/template.json" "orphan template")
file(WRITE "${destination}/template.schema.json" "stray top-level schema")
file(WRITE "${destination}/minimal/obsolete.txt" "stray template file")
execute_process(COMMAND "${CMAKE_COMMAND}"
    "-DPARERGON_PREVIEW_TEMPLATES_DIR=${templates_copy}"
    "-DPARERGON_PREVIEW_DESTINATION=${destination}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/SyncTemplatePreviews.cmake"
    RESULT_VARIABLE sync_result OUTPUT_VARIABLE sync_output ERROR_VARIABLE sync_error)
if(NOT sync_result STREQUAL "0")
    message(FATAL_ERROR "SyncTemplatePreviews failed: ${sync_output}${sync_error}")
endif()
if(EXISTS "${destination}/orphan_template"
        OR EXISTS "${destination}/template.schema.json"
        OR EXISTS "${destination}/minimal/obsolete.txt")
    message(FATAL_ERROR "SyncTemplatePreviews did not prune orphan template entries or stray files.")
endif()
foreach(template_file IN LISTS bundled_templates)
    get_filename_component(template_dir "${template_file}" DIRECTORY)
    get_filename_component(template_name "${template_dir}" NAME)
    foreach(rel IN ITEMS template.json preview.png)
        file(SHA256 "${templates_copy}/${template_name}/${rel}" expected_hash)
        file(SHA256 "${destination}/${template_name}/${rel}" actual_hash)
        if(NOT expected_hash STREQUAL actual_hash)
            message(FATAL_ERROR "SyncTemplatePreviews altered ${template_name}/${rel}.")
        endif()
    endforeach()
endforeach()

set(sync_outside "${test_root}/sync outside")
file(MAKE_DIRECTORY "${sync_outside}")
file(WRITE "${sync_outside}/keep.txt" "outside sync data")
file(SHA256 "${sync_outside}/keep.txt" sync_outside_before)
file(CREATE_LINK "${sync_outside}" "${destination}/orphan_template" SYMBOLIC RESULT sync_link_result)
if(sync_link_result STREQUAL "0")
    execute_process(COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_PREVIEW_TEMPLATES_DIR=${templates_copy}"
        "-DPARERGON_PREVIEW_DESTINATION=${destination}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/SyncTemplatePreviews.cmake"
        RESULT_VARIABLE sync_escape_result OUTPUT_VARIABLE sync_escape_output ERROR_VARIABLE sync_escape_error)
    string(REGEX REPLACE "[ \t\r\n]+" " " sync_escape_message "${sync_escape_output}${sync_escape_error}")
    if(sync_escape_result STREQUAL "0" OR NOT sync_escape_message MATCHES "symbolic link"
            OR NOT IS_SYMLINK "${destination}/orphan_template" OR NOT EXISTS "${sync_outside}/keep.txt")
        message(FATAL_ERROR "SyncTemplatePreviews must refuse to remove an escaping symbolic link.")
    endif()
    file(SHA256 "${sync_outside}/keep.txt" sync_outside_after)
    if(NOT sync_outside_before STREQUAL sync_outside_after)
        message(FATAL_ERROR "SyncTemplatePreviews altered data outside its destination.")
    endif()
    file(REMOVE "${destination}/orphan_template")
endif()

# Missing or corrupt preview.png must fail fast when samples/runner are unavailable (cannot silently pass).
file(WRITE "${templates_copy}/minimal/preview.png" "corrupt png bytes")
execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${preview_config}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/EnsureTemplatePreviews.cmake"
    RESULT_VARIABLE corrupt_result OUTPUT_VARIABLE corrupt_output ERROR_VARIABLE corrupt_error)
if(corrupt_result STREQUAL "0" OR NOT "${corrupt_output}${corrupt_error}" MATCHES "Sample photo manifest is missing")
    message(FATAL_ERROR "Corrupt preview.png was wrongly treated as ready: ${corrupt_output}${corrupt_error}")
endif()
execute_process(COMMAND "${CMAKE_COMMAND}"
    "-DPARERGON_PREVIEW_TEMPLATES_DIR=${templates_copy}"
    "-DPARERGON_PREVIEW_DESTINATION=${destination}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/SyncTemplatePreviews.cmake"
    RESULT_VARIABLE sync_corrupt_result OUTPUT_VARIABLE sync_corrupt_output ERROR_VARIABLE sync_corrupt_error)
if(sync_corrupt_result STREQUAL "0" OR NOT "${sync_corrupt_output}${sync_corrupt_error}" MATCHES "Invalid PNG header")
    message(FATAL_ERROR "SyncTemplatePreviews accepted a corrupt PNG: ${sync_corrupt_output}${sync_corrupt_error}")
endif()

# CleanOutputDirectory cleanup, boundary validation, and symbolic-link guards.
set(clean_root "${test_root}/clean root")
set(clean_release "${clean_root}/release")
set(clean_debug "${clean_root}/debug")
file(MAKE_DIRECTORY
    "${clean_release}/templates/old_template"
    "${clean_release}/assets/obsolete"
    "${clean_debug}")
file(WRITE "${clean_release}/templates/old_template/template.json" "old template")
file(WRITE "${clean_release}/assets/obsolete/a.txt" "obsolete asset")
file(WRITE "${clean_release}/stale.dll" "stale binary")
file(WRITE "${clean_debug}/keep.txt" "sibling configuration")
file(SHA256 "${clean_debug}/keep.txt" debug_before)
foreach(attempt RANGE 1 2)
    execute_process(COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${clean_root}"
        "-DPARERGON_CLEAN_TARGET=${clean_release}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        RESULT_VARIABLE clean_result OUTPUT_VARIABLE clean_output ERROR_VARIABLE clean_error)
    if(NOT clean_result STREQUAL "0" OR EXISTS "${clean_release}" OR IS_SYMLINK "${clean_release}")
        message(FATAL_ERROR "CleanOutputDirectory failed or was not idempotent: ${clean_output}${clean_error}")
    endif()
endforeach()
file(SHA256 "${clean_debug}/keep.txt" debug_after)
if(NOT debug_before STREQUAL debug_after)
    message(FATAL_ERROR "CleanOutputDirectory altered a sibling configuration directory.")
endif()

set(outside "${test_root}/outside clean root")
file(MAKE_DIRECTORY "${outside}")
file(WRITE "${outside}/keep.txt" "outside data")
file(SHA256 "${outside}/keep.txt" outside_before)
foreach(invalid_target IN ITEMS "${clean_root}" "${outside}")
    execute_process(COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${clean_root}"
        "-DPARERGON_CLEAN_TARGET=${invalid_target}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        RESULT_VARIABLE boundary_result OUTPUT_VARIABLE boundary_output ERROR_VARIABLE boundary_error)
    if(boundary_result STREQUAL "0" OR NOT "${boundary_output}${boundary_error}" MATCHES "resolves outside")
        message(FATAL_ERROR "CleanOutputDirectory must reject target outside root (${invalid_target}): ${boundary_output}${boundary_error}")
    endif()
endforeach()

file(CREATE_LINK "${outside}" "${clean_release}" SYMBOLIC RESULT link_result)
if(link_result STREQUAL "0")
    execute_process(COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${clean_root}"
        "-DPARERGON_CLEAN_TARGET=${clean_release}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        RESULT_VARIABLE escape_result OUTPUT_VARIABLE escape_output ERROR_VARIABLE escape_error)
    string(REGEX REPLACE "[ \t\r\n]+" " " escape_message "${escape_output}${escape_error}")
    if(escape_result STREQUAL "0" OR NOT escape_message MATCHES "symbolic link|resolves outside"
            OR NOT IS_SYMLINK "${clean_release}" OR NOT EXISTS "${outside}/keep.txt")
        message(FATAL_ERROR "CleanOutputDirectory must preserve an escaping symbolic-link target.")
    endif()
    file(REMOVE "${clean_release}")

    set(parent_link_root "${test_root}/parent link root")
    file(MAKE_DIRECTORY "${parent_link_root}")
    file(CREATE_LINK "${outside}" "${parent_link_root}/linked_parent" SYMBOLIC RESULT parent_link_result)
    if(NOT parent_link_result STREQUAL "0")
        message(FATAL_ERROR "Could not create the parent directory link fixture: ${parent_link_result}")
    endif()
    execute_process(COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${parent_link_root}"
        "-DPARERGON_CLEAN_TARGET=${parent_link_root}/linked_parent/nested"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        RESULT_VARIABLE parent_result OUTPUT_VARIABLE parent_output ERROR_VARIABLE parent_error)
    string(REGEX REPLACE "[ \t\r\n]+" " " parent_message "${parent_output}${parent_error}")
    if(parent_result STREQUAL "0" OR NOT parent_message MATCHES "symbolic link"
            OR NOT EXISTS "${outside}/keep.txt")
        message(FATAL_ERROR "CleanOutputDirectory must reject symbolic-link parent directories.")
    endif()

    set(nested_output "${clean_root}/nested link output")
    file(MAKE_DIRECTORY "${nested_output}/keep")
    file(WRITE "${nested_output}/keep/stale.json" "unchanged stale file")
    file(CREATE_LINK "${outside}" "${nested_output}/linked" SYMBOLIC RESULT nested_link_result)
    if(NOT nested_link_result STREQUAL "0")
        message(FATAL_ERROR "Could not create the nested directory link fixture: ${nested_link_result}")
    endif()
    execute_process(COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${clean_root}"
        "-DPARERGON_CLEAN_TARGET=${nested_output}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        RESULT_VARIABLE nested_result OUTPUT_VARIABLE nested_stdout ERROR_VARIABLE nested_stderr)
    string(REGEX REPLACE "[ \t\r\n]+" " " nested_message "${nested_stdout}${nested_stderr}")
    if(nested_result STREQUAL "0" OR NOT nested_message MATCHES "contains a symbolic link"
            OR NOT EXISTS "${nested_output}/keep/stale.json" OR NOT EXISTS "${outside}/keep.txt")
        message(FATAL_ERROR "CleanOutputDirectory must reject nested links before deleting any files.")
    endif()
    file(SHA256 "${outside}/keep.txt" outside_after)
    if(NOT outside_before STREQUAL outside_after)
        message(FATAL_ERROR "CleanOutputDirectory changed data outside its target directory.")
    endif()
else()
    message(STATUS "Symbolic-link cleanup guard fixture is unavailable on this host: ${link_result}")
endif()
message(STATUS "Unified template staging checks passed: self-contained preview readiness, sync, corruption guard, clean output and path boundaries.")
