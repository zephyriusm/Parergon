cmake_minimum_required(VERSION 3.25)

if(NOT PARERGON_CLEAN_ROOT OR NOT PARERGON_CLEAN_TARGET)
    message(FATAL_ERROR "PARERGON_CLEAN_ROOT and PARERGON_CLEAN_TARGET are required.")
endif()

if(IS_SYMLINK "${PARERGON_CLEAN_ROOT}")
    message(FATAL_ERROR "Clean root cannot be a symbolic link: ${PARERGON_CLEAN_ROOT}")
endif()
if(EXISTS "${PARERGON_CLEAN_ROOT}" AND NOT IS_DIRECTORY "${PARERGON_CLEAN_ROOT}")
    message(FATAL_ERROR "Clean root must be a directory: ${PARERGON_CLEAN_ROOT}")
endif()

cmake_path(SET root_path NORMALIZE "${PARERGON_CLEAN_ROOT}")
cmake_path(SET target_path NORMALIZE "${PARERGON_CLEAN_TARGET}")
cmake_path(ABSOLUTE_PATH root_path OUTPUT_VARIABLE root_abs)
cmake_path(ABSOLUTE_PATH target_path OUTPUT_VARIABLE target_abs)
string(REGEX REPLACE "/+$" "" root_abs "${root_abs}")
string(REGEX REPLACE "/+$" "" target_abs "${target_abs}")

file(RELATIVE_PATH rel_norm "${root_abs}" "${target_abs}")
if(IS_ABSOLUTE "${rel_norm}" OR rel_norm MATCHES "^\\.\\.(/|$)" OR rel_norm STREQUAL "" OR rel_norm STREQUAL ".")
    message(FATAL_ERROR "Clean target resolves outside clean root: ${PARERGON_CLEAN_TARGET}")
endif()

if(NOT EXISTS "${root_abs}")
    return()
endif()

file(REAL_PATH "${root_abs}" root_real)

cmake_path(GET rel_norm PARENT_PATH parent_rel)
set(ancestors "")
while(parent_rel AND NOT parent_rel STREQUAL ".")
    list(PREPEND ancestors "${parent_rel}")
    cmake_path(GET parent_rel PARENT_PATH parent_rel)
endwhile()
foreach(ancestor IN LISTS ancestors)
    if(IS_SYMLINK "${root_abs}/${ancestor}")
        message(FATAL_ERROR
            "A parent of clean target is a symbolic link; automatic cleanup is refused: ${ancestor}")
    endif()
endforeach()

if(EXISTS "${target_abs}" OR IS_SYMLINK "${target_abs}")
    # REAL_PATH does not reliably follow directory links on Windows. Refuse
    # links before recursive removal instead of trusting their textual prefix.
    if(IS_SYMLINK "${target_abs}")
        message(FATAL_ERROR
            "The clean target is a symbolic link; automatic cleanup is refused: ${PARERGON_CLEAN_TARGET}")
    endif()
    if(IS_DIRECTORY "${target_abs}")
        file(GLOB_RECURSE nested_entries LIST_DIRECTORIES true "${target_abs}/*")
        foreach(entry IN LISTS nested_entries)
            if(IS_SYMLINK "${entry}")
                message(FATAL_ERROR
                    "The clean target contains a symbolic link; automatic cleanup is refused: ${entry}")
            endif()
        endforeach()
    endif()
    file(REAL_PATH "${target_abs}" resolved)
    file(RELATIVE_PATH relative "${root_real}" "${resolved}")
    if(IS_ABSOLUTE "${relative}" OR relative MATCHES "^\\.\\.(/|$)" OR relative STREQUAL "" OR relative STREQUAL ".")
        message(FATAL_ERROR
            "The clean target resolves outside clean root: ${PARERGON_CLEAN_TARGET}")
    endif()
    file(REMOVE_RECURSE "${target_abs}")
endif()
