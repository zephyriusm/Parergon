cmake_minimum_required(VERSION 3.25)

if(NOT PARERGON_PREVIEW_CONFIG OR NOT EXISTS "${PARERGON_PREVIEW_CONFIG}")
    message(FATAL_ERROR "A generated PARERGON_PREVIEW_CONFIG file is required.")
endif()
include("${PARERGON_PREVIEW_CONFIG}")

function(parergon_check_template_previews result)
    file(GLOB template_files LIST_DIRECTORIES false
        "${PARERGON_PREVIEW_TEMPLATES_DIR}/*/template.json")
    if(NOT template_files)
        message(FATAL_ERROR "No bundled templates found under: ${PARERGON_PREVIEW_TEMPLATES_DIR}")
    endif()
    set(all_valid TRUE)
    foreach(template_file IN LISTS template_files)
        get_filename_component(template_dir "${template_file}" DIRECTORY)
        if(IS_SYMLINK "${template_dir}")
            message(FATAL_ERROR "Bundled template directory cannot be a symbolic link: ${template_dir}")
        endif()
        set(preview_file "${template_dir}/preview.png")
        if(NOT EXISTS "${preview_file}" OR IS_DIRECTORY "${preview_file}" OR IS_SYMLINK "${preview_file}")
            set(all_valid FALSE)
            break()
        endif()
        file(READ "${preview_file}" header LIMIT 8 HEX)
        if(NOT header STREQUAL "89504e470d0a1a0a")
            set(all_valid FALSE)
            break()
        endif()
    endforeach()
    set(${result} "${all_valid}" PARENT_SCOPE)
endfunction()

file(MAKE_DIRECTORY "${PARERGON_PREVIEW_RUNNER_ROOT}")
file(LOCK "${PARERGON_PREVIEW_RUNNER_ROOT}/generation.lock" GUARD PROCESS TIMEOUT 120)

if(NOT PARERGON_PREVIEW_FORCE)
    parergon_check_template_previews(previews_ready)
    if(previews_ready)
        message(STATUS "Built-in template previews are ready.")
        return()
    endif()
endif()

if(NOT EXISTS "${PARERGON_PREVIEW_SAMPLES}" OR IS_DIRECTORY "${PARERGON_PREVIEW_SAMPLES}")
    message(FATAL_ERROR "Sample photo manifest is missing: ${PARERGON_PREVIEW_SAMPLES}")
endif()

string(RANDOM LENGTH 12 ALPHABET 0123456789abcdef nonce)
set(runner "${PARERGON_PREVIEW_RUNNER_ROOT}/${nonce}")
file(MAKE_DIRECTORY "${runner}")

file(GLOB_RECURSE runtime_candidates LIST_DIRECTORIES false
    RELATIVE "${PARERGON_PREVIEW_MANAGED_DIR}" "${PARERGON_PREVIEW_MANAGED_DIR}/*")
foreach(path IN LISTS runtime_candidates)
    if(path MATCHES "(\\.dll|\\.dylib|\\.so(\\.[0-9]+)*|\\.deps\\.json|\\.runtimeconfig\\.json)$")
        get_filename_component(parent "${path}" DIRECTORY)
        if(parent)
            file(MAKE_DIRECTORY "${runner}/${parent}")
        endif()
        file(COPY_FILE "${PARERGON_PREVIEW_MANAGED_DIR}/${path}" "${runner}/${path}")
    endif()
endforeach()

foreach(group IN ITEMS fonts logos samples)
    if(EXISTS "${PARERGON_PREVIEW_REPOSITORY}/assets/${group}")
        file(COPY "${PARERGON_PREVIEW_REPOSITORY}/assets/${group}" DESTINATION "${runner}/assets")
    endif()
endforeach()

file(MAKE_DIRECTORY "${runner}/config")
file(COPY_FILE "${PARERGON_PREVIEW_REPOSITORY}/config/defaults.json" "${runner}/config/defaults.json")

foreach(path IN ITEMS "${PARERGON_PREVIEW_RENDERER}" "${PARERGON_PREVIEW_TEXT_MEASUREMENT}")
    get_filename_component(name "${path}" NAME)
    file(COPY_FILE "${path}" "${runner}/${name}")
endforeach()

message(STATUS "Generating missing or forced built-in template previews...")
set(arguments
    generate-template-previews
    --samples "${PARERGON_PREVIEW_SAMPLES}"
    --templates "${PARERGON_PREVIEW_TEMPLATES_DIR}")
if(PARERGON_PREVIEW_FORCE)
    list(APPEND arguments --force)
endif()

execute_process(
    COMMAND "${PARERGON_PREVIEW_DOTNET}" "${runner}/Parergon.dll" ${arguments}
    WORKING_DIRECTORY "${PARERGON_PREVIEW_REPOSITORY}"
    RESULT_VARIABLE generation_result
)
file(REMOVE_RECURSE "${runner}")
if(NOT generation_result EQUAL 0)
    message(FATAL_ERROR "Template preview generation failed (${generation_result}).")
endif()

parergon_check_template_previews(previews_ready_after)
if(NOT previews_ready_after)
    message(FATAL_ERROR "Built-in template previews remain incomplete after generation.")
endif()
