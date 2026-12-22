include("${CMAKE_CURRENT_LIST_DIR}/PackageCommon.cmake")
include("${CMAKE_CURRENT_LIST_DIR}/MacOSBundle.cmake")
if(NOT CMAKE_HOST_APPLE OR NOT PARERGON_PACKAGE_RUNTIME MATCHES "^osx-(arm64|x64)$")
    message(FATAL_ERROR "macOS packaging must run on a Mac with an osx-arm64 or osx-x64 publication.")
endif()
foreach(tool IN ITEMS sips iconutil codesign xcrun hdiutil plutil lipo)
    find_program(${tool} NAMES "${tool}" REQUIRED)
endforeach()
set(signing_identity "$ENV{PARERGON_MACOS_SIGNING_IDENTITY}")
set(notary_profile "$ENV{PARERGON_MACOS_NOTARY_PROFILE}")
if(notary_profile AND NOT signing_identity)
    message(FATAL_ERROR "macOS notarization requires PARERGON_MACOS_SIGNING_IDENTITY.")
endif()
if(signing_identity AND NOT signing_identity MATCHES "^Developer ID Application:")
    message(FATAL_ERROR "Use a Developer ID Application identity for direct macOS distribution.")
endif()
parergon_package_stage(stage)
get_filename_component(batch_directory "${stage}" DIRECTORY)
set(image_root "${batch_directory}/image")
set(bundle "${image_root}/Parergon.app")
set(contents "${bundle}/Contents")
parergon_macos_stage_bundle("${stage}" "${bundle}" "${PARERGON_PACKAGE_INFO_PLIST}")
parergon_package_run("${plutil}" -lint "${contents}/Info.plist")
# Exercise the same interpreter and bundled path used by the application before
# signing seals the bundle. A script without its portable modules cannot ship.
parergon_package_run(/usr/bin/perl
    "${contents}/MacOS/tools/exiftool-13.59/perl/exiftool.pl" -ver)
file(CHMOD "${contents}/MacOS/Parergon" "${contents}/MacOS/tools/parergon-updater"
    PERMISSIONS OWNER_READ OWNER_WRITE OWNER_EXECUTE GROUP_READ GROUP_EXECUTE WORLD_READ WORLD_EXECUTE)

set(iconset "${batch_directory}/Parergon.iconset")
file(MAKE_DIRECTORY "${iconset}")
foreach(size IN ITEMS 16 32 128 256 512)
    math(EXPR retina_size "${size} * 2")
    parergon_package_run("${sips}" -z "${size}" "${size}"
        "${PARERGON_PACKAGE_SOURCE}/branding/zephyrius_yuanjiao_logo.png"
        --out "${iconset}/icon_${size}x${size}.png")
    parergon_package_run("${sips}" -z "${retina_size}" "${retina_size}"
        "${PARERGON_PACKAGE_SOURCE}/branding/zephyrius_yuanjiao_logo.png"
        --out "${iconset}/icon_${size}x${size}@2x.png")
endforeach()
parergon_package_run("${iconutil}" -c icns "${iconset}" -o "${contents}/Resources/Parergon.icns")

if(PARERGON_PACKAGE_RUNTIME STREQUAL "osx-arm64")
    set(architecture arm64)
else()
    set(architecture x86_64)
endif()
set(identity -)
set(sign_options "")
if(signing_identity)
    set(identity "${signing_identity}")
    set(sign_options --timestamp --options runtime)
endif()
parergon_macos_sign_bundle("${bundle}" "${architecture}" "${identity}"
    "${PARERGON_PACKAGE_SOURCE}/packaging/macos/Entitlements.plist" ${sign_options})

if(notary_profile)
    find_program(ditto NAMES ditto REQUIRED)
    set(notary_archive "${batch_directory}/Parergon.zip")
    parergon_package_run("${ditto}" -c -k --sequesterRsrc --keepParent "${bundle}" "${notary_archive}")
    parergon_package_run("${xcrun}" notarytool submit "${notary_archive}"
        --keychain-profile "${notary_profile}" --wait)
    parergon_package_run("${xcrun}" stapler staple "${bundle}")
    parergon_package_run("${xcrun}" stapler validate "${bundle}")
endif()

file(CREATE_LINK /Applications "${image_root}/Applications" SYMBOLIC)
set(image "${batch_directory}/Parergon-${PARERGON_PACKAGE_VERSION}-${PARERGON_PACKAGE_RUNTIME}.dmg")
parergon_package_run("${hdiutil}" create -volname Parergon -srcfolder "${image_root}"
    -format UDZO -ov "${image}")
if(signing_identity)
    parergon_package_run("${codesign}" --force --timestamp --sign "${signing_identity}" "${image}")
endif()
if(notary_profile)
    parergon_package_run("${xcrun}" notarytool submit "${image}"
        --keychain-profile "${notary_profile}" --wait)
    parergon_package_run("${xcrun}" stapler staple "${image}")
    parergon_package_run("${xcrun}" stapler validate "${image}")
endif()
file(COPY "${image}" DESTINATION "${PARERGON_PACKAGE_OUTPUT}")
get_filename_component(image_name "${image}" NAME)
parergon_package_checksum("${PARERGON_PACKAGE_OUTPUT}/${image_name}")
