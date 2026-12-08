cmake_minimum_required(VERSION 3.20)

if(CMAKE_SOURCE_DIR STREQUAL CMAKE_CURRENT_SOURCE_DIR)
    project(parergon_updater VERSION 0.1.0 LANGUAGES CXX)
    option(BUILD_TESTING "Build and run Parergon updater tests" OFF)
    include(CTest)
endif()

add_library(parergon_updater_core STATIC
    src/updater_core.cpp
)
target_compile_features(parergon_updater_core PUBLIC cxx_std_20)
target_include_directories(parergon_updater_core
    PUBLIC
        $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/src>
)
set_target_properties(parergon_updater_core PROPERTIES
    CXX_EXTENSIONS OFF
)

add_executable(parergon_updater
    src/main.cpp
)
target_link_libraries(parergon_updater PRIVATE parergon_updater_core)
target_compile_features(parergon_updater PRIVATE cxx_std_20)
set_target_properties(parergon_updater PROPERTIES
    OUTPUT_NAME "parergon-updater"
    CXX_EXTENSIONS OFF
)

if(MSVC)
    # 静态链接 CRT，确保更新器复制到临时目录单独运行时不依赖运行库 DLL。
    set_target_properties(parergon_updater_core parergon_updater PROPERTIES
        MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>"
    )
    target_compile_options(parergon_updater_core PRIVATE /W4 /permissive- /utf-8 /Zc:__cplusplus)
    target_compile_options(parergon_updater PRIVATE /W4 /permissive- /utf-8 /Zc:__cplusplus)
else()
    target_compile_options(parergon_updater_core PRIVATE -Wall -Wextra -Wpedantic)
    target_compile_options(parergon_updater PRIVATE -Wall -Wextra -Wpedantic)
endif()

if(BUILD_TESTING)
    add_executable(parergon_updater_tests
        tests/updater_core_tests.cpp
    )
    add_dependencies(parergon_updater_tests parergon_updater)
    target_link_libraries(parergon_updater_tests PRIVATE parergon_updater_core)
    target_compile_features(parergon_updater_tests PRIVATE cxx_std_20)
    target_compile_definitions(parergon_updater_tests
        PRIVATE
            PARERGON_UPDATER_EXECUTABLE="$<TARGET_FILE:parergon_updater>"
    )
    set_target_properties(parergon_updater_tests PROPERTIES
        CXX_EXTENSIONS OFF
    )
    if(MSVC)
        set_target_properties(parergon_updater_tests PROPERTIES
            MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>"
        )
        target_compile_options(parergon_updater_tests PRIVATE /W4 /permissive- /utf-8 /Zc:__cplusplus)
    else()
        target_compile_options(parergon_updater_tests PRIVATE -Wall -Wextra -Wpedantic)
    endif()
    add_test(NAME parergon_updater_tests COMMAND parergon_updater_tests)
    set_tests_properties(parergon_updater_tests PROPERTIES TIMEOUT 30)
endif()
