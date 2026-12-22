cmake_minimum_required(VERSION 3.25)

if(NOT CMAKE_HOST_APPLE)
    message(FATAL_ERROR "The macOS bundle smoke test requires real macOS signing tools.")
endif()

function(check_macos_bundle)
    set(PARERGON_PACKAGE_CONFIG "${config}")
    include("${PARERGON_TEST_SOURCE_DIR}/cmake/PackageCommon.cmake")
    include("${PARERGON_TEST_SOURCE_DIR}/cmake/MacOSBundle.cmake")
    find_program(lipo NAMES lipo REQUIRED)
    find_program(codesign NAMES codesign REQUIRED)
    find_program(xcrun NAMES xcrun REQUIRED)
    cmake_host_system_information(RESULT architecture QUERY OS_PLATFORM)
    if(NOT architecture MATCHES "^(arm64|x86_64)$")
        message(FATAL_ERROR "Unexpected macOS smoke-test architecture: ${architecture}.")
    endif()

    set(fixture_root "${test_root}/macOS bundle with spaces")
    set(payload "${fixture_root}/input payload")
    set(bundle "${fixture_root}/output image/Parergon.app")
    set(info_plist "${fixture_root}/Info.plist")
    set(entitlements "${fixture_root}/Entitlements.plist")
    file(MAKE_DIRECTORY "${payload}/assets/samples"
        "${payload}/licenses/third_party/json-3.12.0"
        "${payload}/native"
        "${payload}/tools/exiftool-13.59/perl")
    # System binaries may contain arm64e rather than arm64. Compile a tiny
    # fixture for the exact packaging architecture instead of relying on them.
    file(WRITE "${fixture_root}/fixture.c" "int main(void) { return 0; }\n")
    parergon_package_run("${xcrun}" --sdk macosx clang -arch "${architecture}"
        "${fixture_root}/fixture.c" -o "${fixture_root}/fixture executable")
    foreach(name IN ITEMS Parergon native/helper tools/parergon-updater)
        file(COPY_FILE "${fixture_root}/fixture executable" "${payload}/${name}")
        file(CHMOD "${payload}/${name}"
            PERMISSIONS OWNER_READ OWNER_WRITE OWNER_EXECUTE GROUP_READ GROUP_EXECUTE WORLD_READ WORLD_EXECUTE)
    endforeach()
    file(WRITE "${payload}/tools/package-manifest.txt" "Parergon\nnative/helper\ntools/parergon-updater\n")
    file(WRITE "${payload}/tools/exiftool-13.59/perl/exiftool.pl" "#!/usr/bin/perl\n")
    file(WRITE "${payload}/assets/samples/default.png" "resource fixture\n")
    file(WRITE "${payload}/licenses/third_party/json-3.12.0/LICENSE" "license fixture\n")
    file(WRITE "${info_plist}" [=[<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
    <key>CFBundleIdentifier</key><string>org.parergon.tests.bundle</string>
    <key>CFBundleName</key><string>Parergon</string>
    <key>CFBundleExecutable</key><string>Parergon</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>1.0.0</string>
    <key>CFBundleVersion</key><string>1.0.0</string>
</dict></plist>
]=])
    file(WRITE "${entitlements}" [=[<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict/></plist>
]=])
    set(fixture_files Parergon native/helper tools/parergon-updater
        tools/package-manifest.txt tools/exiftool-13.59/perl/exiftool.pl
        assets/samples/default.png licenses/third_party/json-3.12.0/LICENSE)
    foreach(relative IN LISTS fixture_files)
        string(MAKE_C_IDENTIFIER "${relative}" key)
        file(SHA256 "${payload}/${relative}" "original_hash_${key}")
    endforeach()

    parergon_macos_stage_bundle("${payload}" "${bundle}" "${info_plist}")
    foreach(name IN ITEMS Parergon native/helper tools/parergon-updater)
        string(MAKE_C_IDENTIFIER "${name}" key)
        set(native "${bundle}/Contents/MacOS/${name}")
        set(alias "${bundle}/Contents/Resources/payload/${name}")
        if(NOT EXISTS "${native}" OR IS_SYMLINK "${native}")
            message(FATAL_ERROR "Native executable is not a real bundle file: ${name}.")
        endif()
        if(NOT IS_SYMLINK "${alias}" OR NOT EXISTS "${alias}")
            message(FATAL_ERROR "Payload native lookup requires a readable alias: ${name}.")
        endif()
        file(READ_SYMLINK "${alias}" target)
        file(REAL_PATH "${alias}" actual_target)
        file(REAL_PATH "${native}" expected_target)
        if(IS_ABSOLUTE "${target}" OR NOT actual_target STREQUAL expected_target)
            message(FATAL_ERROR "Payload native alias must stay relative and inside the bundle: ${name}.")
        endif()
        file(SHA256 "${alias}" aliased_hash)
        if(NOT aliased_hash STREQUAL "${original_hash_${key}}")
            message(FATAL_ERROR "Payload native alias is not readable: ${name}.")
        endif()
    endforeach()
    foreach(relative IN ITEMS tools/package-manifest.txt tools/exiftool-13.59 assets licenses)
        set(alias "${bundle}/Contents/MacOS/${relative}")
        set(resource "${bundle}/Contents/Resources/payload/${relative}")
        if(NOT IS_SYMLINK "${alias}" OR NOT EXISTS "${resource}" OR IS_SYMLINK "${resource}")
            message(FATAL_ERROR "A resource requires real storage and a MacOS alias: ${relative}.")
        endif()
        file(READ_SYMLINK "${alias}" target)
        if(IS_ABSOLUTE "${target}")
            message(FATAL_ERROR "Bundle resource aliases must remain relative: ${relative}.")
        endif()
        file(REAL_PATH "${alias}" actual_target)
        file(REAL_PATH "${resource}" expected_target)
        if(NOT actual_target STREQUAL expected_target)
            message(FATAL_ERROR "Bundle resource alias resolves to the wrong target: ${relative}.")
        endif()
    endforeach()
    foreach(relative IN LISTS fixture_files)
        string(MAKE_C_IDENTIFIER "${relative}" key)
        file(SHA256 "${bundle}/Contents/MacOS/${relative}" staged_hash)
        if(NOT staged_hash STREQUAL "${original_hash_${key}}")
            message(FATAL_ERROR "Bundle staging lost resource contents: ${relative}.")
        endif()
    endforeach()

    # Exercise real inside-out signing and launch the staged executables.
    # Nested Mach-O binaries stay under Contents/MacOS; non-Mach-O directories stay under Resources.
    parergon_macos_sign_bundle("${bundle}" "${architecture}" - "${entitlements}")
    parergon_package_run("${bundle}/Contents/MacOS/Parergon")
    parergon_package_run("${bundle}/Contents/Resources/payload/native/helper")
    parergon_package_run("${bundle}/Contents/Resources/payload/tools/parergon-updater")
    foreach(relative IN LISTS fixture_files)
        string(MAKE_C_IDENTIFIER "${relative}" key)
        file(SHA256 "${payload}/${relative}" unchanged_hash)
        if(NOT unchanged_hash STREQUAL "${original_hash_${key}}")
            message(FATAL_ERROR "Bundle staging or signing changed the publication: ${relative}.")
        endif()
    endforeach()
    message(STATUS "macOS bundle checks passed: native executables, resource aliases, nested resources, isolated input and ad-hoc signed executable launch.")
endfunction()

check_macos_bundle()
