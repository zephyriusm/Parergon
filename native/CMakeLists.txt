cmake_minimum_required(VERSION 3.20)

if(CMAKE_SOURCE_DIR STREQUAL CMAKE_CURRENT_SOURCE_DIR)
    project(ParergonNative VERSION 0.1.0 LANGUAGES C CXX)
endif()

add_subdirectory(watermark_core)
add_subdirectory(updater)

# The root application stage consumes these targets through TARGET_FILE and
# TARGET_FILE_NAME, without assuming platform filenames or configuration paths.
add_custom_target(parergon_native)
add_dependencies(parergon_native watermark_renderer watermark_text_measurement parergon_updater)

if(BUILD_TESTING)
    add_custom_target(parergon_native_tests)
    foreach(_parergon_subdir IN ITEMS watermark_core updater)
        get_property(_parergon_native_targets
            DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/${_parergon_subdir}"
            PROPERTY BUILDSYSTEM_TARGETS)
        get_property(_parergon_native_tests
            DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/${_parergon_subdir}"
            PROPERTY TESTS)
        foreach(_parergon_target IN LISTS _parergon_native_targets)
            # Existing native tests use the executable target's name as the CTest
            # name. This also respects fixture-gated tests and excludes review tools.
            if(_parergon_target IN_LIST _parergon_native_tests)
                get_target_property(_parergon_target_type "${_parergon_target}" TYPE)
                if(_parergon_target_type STREQUAL "EXECUTABLE")
                    add_dependencies(parergon_native_tests "${_parergon_target}")
                endif()
            endif()
        endforeach()
    endforeach()
    unset(_parergon_subdir)
    unset(_parergon_native_targets)
    unset(_parergon_native_tests)
    unset(_parergon_target)
    unset(_parergon_target_type)
endif()
