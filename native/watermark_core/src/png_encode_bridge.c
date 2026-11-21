#include "png_encode_bridge.h"

#include <limits.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#include <png.h>

typedef struct WatermarkPngEncoderState {
    png_structp    png;
    png_infop      info;
    unsigned char *output_data;
    size_t         output_size;
    size_t         output_capacity;
    char           message[WATERMARK_PNG_ENCODE_ERROR_MESSAGE_CAPACITY];
} WatermarkPngEncoderState;

static void
watermark_png_set_error_message(char *destination, size_t destination_capacity, const char *message)
{
    size_t message_length = 0;

    if (destination == NULL || destination_capacity == 0) {
        return;
    }

    if (message == NULL || message[0] == '\0') {
        message = "PNG encoder failed.";
    }

    while (message[message_length] != '\0' && message_length + 1 < destination_capacity) {
        ++message_length;
    }

    memcpy(destination, message, message_length);
    destination[message_length] = '\0';
}

static void watermark_png_record_error(WatermarkPngEncoderState *state, const char *message)
{
    if (state == NULL) {
        return;
    }

    watermark_png_set_error_message(state->message, sizeof(state->message), message);
}

static void watermark_png_error_callback(png_structp png, png_const_charp message)
{
    WatermarkPngEncoderState *state = (WatermarkPngEncoderState *)png_get_error_ptr(png);
    watermark_png_record_error(state, message);
    png_longjmp(png, 1);
}

static void watermark_png_warning_callback(png_structp png, png_const_charp message)
{
    WatermarkPngEncoderState *state = (WatermarkPngEncoderState *)png_get_error_ptr(png);
    (void)state;
    (void)message;
}

static void watermark_png_encoder_state_destroy(WatermarkPngEncoderState *state)
{
    if (state == NULL) {
        return;
    }

    if (state->png != NULL) {
        png_destroy_write_struct(&state->png, &state->info);
    }

    free(state->output_data);
    free(state);
}

static int watermark_png_checked_add(size_t left, size_t right, size_t *sum)
{
    if (sum == NULL || right > ((size_t)-1) - left) {
        return 0;
    }

    *sum = left + right;
    return 1;
}

static int watermark_png_checked_multiply(size_t left, size_t right, size_t *product)
{
    if (product == NULL || (left != 0 && right > ((size_t)-1) / left)) {
        return 0;
    }

    *product = left * right;
    return 1;
}

static int watermark_png_is_little_endian(void)
{
    const unsigned short value = 1;
    return *((const unsigned char *)&value) == 1;
}

static size_t watermark_png_bytes_per_pixel(WatermarkPngEncodePixelFormat pixel_format)
{
    switch (pixel_format) {
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB8:
            return 3;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA8:
            return 4;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB16:
            return 6;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA16:
            return 8;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_UNKNOWN:
        default:
            return 0;
    }
}

static int watermark_png_color_type(WatermarkPngEncodePixelFormat pixel_format)
{
    switch (pixel_format) {
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB8:
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB16:
            return PNG_COLOR_TYPE_RGB;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA8:
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA16:
            return PNG_COLOR_TYPE_RGB_ALPHA;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_UNKNOWN:
        default:
            return -1;
    }
}

static int watermark_png_bit_depth(WatermarkPngEncodePixelFormat pixel_format)
{
    switch (pixel_format) {
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB8:
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA8:
            return 8;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB16:
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA16:
            return 16;
        case WATERMARK_PNG_ENCODE_PIXEL_FORMAT_UNKNOWN:
        default:
            return 0;
    }
}

static int watermark_png_append_output(WatermarkPngEncoderState *state,
                                       const unsigned char      *data,
                                       size_t                    length)
{
    size_t         required_capacity;
    size_t         new_capacity;
    unsigned char *resized_data;

    if (state == NULL || (data == NULL && length != 0)
        || !watermark_png_checked_add(state->output_size, length, &required_capacity)) {
        return 0;
    }

    if (required_capacity <= state->output_capacity) {
        if (length != 0) {
            memcpy(state->output_data + state->output_size, data, length);
        }
        state->output_size = required_capacity;
        return 1;
    }

    new_capacity = state->output_capacity == 0 ? 4096 : state->output_capacity;
    while (new_capacity < required_capacity) {
        if (new_capacity > ((size_t)-1) / 2) {
            new_capacity = required_capacity;
            break;
        }

        new_capacity *= 2;
    }

    resized_data = (unsigned char *)realloc(state->output_data, new_capacity);
    if (resized_data == NULL) {
        return 0;
    }

    state->output_data     = resized_data;
    state->output_capacity = new_capacity;
    if (length != 0) {
        memcpy(state->output_data + state->output_size, data, length);
    }
    state->output_size = required_capacity;
    return 1;
}

static void watermark_png_write_callback(png_structp png, png_bytep data, png_size_t length)
{
    WatermarkPngEncoderState *state         = (WatermarkPngEncoderState *)png_get_io_ptr(png);
    const size_t              output_length = (size_t)length;

    if ((png_size_t)output_length != length
        || !watermark_png_append_output(state, data, output_length)) {
        png_error(png, "Not enough memory to collect PNG output.");
    }
}

static void watermark_png_flush_callback(png_structp png)
{
    (void)png;
}

static WatermarkPngEncodeStatus watermark_png_reject_invalid_input(char  *error_message,
                                                                   size_t error_message_capacity,
                                                                   const char *message)
{
    watermark_png_set_error_message(error_message, error_message_capacity, message);
    return WATERMARK_PNG_ENCODE_STATUS_INVALID_INPUT;
}

WatermarkPngEncodeStatus watermark_png_encode(const unsigned char             *pixels,
                                              size_t                           width,
                                              size_t                           height,
                                              size_t                           row_stride,
                                              WatermarkPngEncodePixelFormat    pixel_format,
                                              int                              compression_level,
                                              WatermarkPngEncodeFilterStrategy filter_strategy,
                                              const unsigned char             *icc_data,
                                              size_t                           icc_size,
                                              unsigned char                  **output_data,
                                              size_t                          *output_size,
                                              char                            *error_message,
                                              size_t error_message_capacity)
{
    WatermarkPngEncoderState *state;
    size_t                    bytes_per_pixel;
    size_t                    minimum_row_stride;
    size_t                    last_row_offset;
    int                       color_type;
    int                       bit_depth;
    int                       filter_mask         = 0;
    int                       has_explicit_filter = 0;
    unsigned char            *completed_data;
    size_t                    completed_size;

    if (output_data == NULL || output_size == NULL) {
        return watermark_png_reject_invalid_input(
            error_message, error_message_capacity, "PNG encoded output storage is required.");
    }

    *output_data = NULL;
    *output_size = 0;

    if (pixels == NULL || width == 0 || height == 0) {
        return watermark_png_reject_invalid_input(
            error_message,
            error_message_capacity,
            "PNG input pixels and dimensions must be available.");
    }

    if (compression_level < 0 || compression_level > 9) {
        return watermark_png_reject_invalid_input(error_message,
                                                  error_message_capacity,
                                                  "PNG compression level must be between 0 and 9.");
    }

    switch (filter_strategy) {
        case WATERMARK_PNG_ENCODE_FILTER_DEFAULT:
            break;
        case WATERMARK_PNG_ENCODE_FILTER_NONE:
            filter_mask         = PNG_FILTER_NONE;
            has_explicit_filter = 1;
            break;
        case WATERMARK_PNG_ENCODE_FILTER_SUB:
            filter_mask         = PNG_FILTER_SUB;
            has_explicit_filter = 1;
            break;
        case WATERMARK_PNG_ENCODE_FILTER_UP:
            filter_mask         = PNG_FILTER_UP;
            has_explicit_filter = 1;
            break;
        case WATERMARK_PNG_ENCODE_FILTER_AVERAGE:
            filter_mask         = PNG_FILTER_AVG;
            has_explicit_filter = 1;
            break;
        case WATERMARK_PNG_ENCODE_FILTER_PAETH:
            filter_mask         = PNG_FILTER_PAETH;
            has_explicit_filter = 1;
            break;
        default:
            return watermark_png_reject_invalid_input(
                error_message, error_message_capacity, "PNG filter strategy is not supported.");
    }

    if ((icc_data == NULL && icc_size != 0) || icc_size > PNG_UINT_31_MAX) {
        return watermark_png_reject_invalid_input(
            error_message,
            error_message_capacity,
            "PNG ICC profile data is invalid or exceeds libpng limits.");
    }

    bytes_per_pixel = watermark_png_bytes_per_pixel(pixel_format);
    color_type      = watermark_png_color_type(pixel_format);
    bit_depth       = watermark_png_bit_depth(pixel_format);
    if (bytes_per_pixel == 0 || color_type < 0 || bit_depth == 0) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "PNG pixel format is not supported by this encoder.");
        return WATERMARK_PNG_ENCODE_STATUS_UNSUPPORTED_PIXEL_FORMAT;
    }

    if (!watermark_png_checked_multiply(width, bytes_per_pixel, &minimum_row_stride)
        || row_stride < minimum_row_stride
        || (height > 1
            && !watermark_png_checked_multiply(height - 1, row_stride, &last_row_offset))) {
        return watermark_png_reject_invalid_input(
            error_message,
            error_message_capacity,
            "PNG input row layout exceeds the native address space.");
    }

    (void)last_row_offset;

    if (width > 0x7FFFFFFFU || height > 0x7FFFFFFFU || width > UINT_MAX || height > UINT_MAX) {
        return watermark_png_reject_invalid_input(
            error_message, error_message_capacity, "PNG dimensions exceed libpng limits.");
    }

    state = (WatermarkPngEncoderState *)calloc(1, sizeof(WatermarkPngEncoderState));
    if (state == NULL) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "Not enough memory to initialize the PNG encoder.");
        return WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED;
    }

    state->png = png_create_write_struct(
        PNG_LIBPNG_VER_STRING, state, watermark_png_error_callback, watermark_png_warning_callback);
    if (state->png == NULL) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "Not enough memory to create the PNG write structure.");
        watermark_png_encoder_state_destroy(state);
        return WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED;
    }

    if (setjmp(png_jmpbuf(state->png)) != 0) {
        watermark_png_set_error_message(error_message, error_message_capacity, state->message);
        watermark_png_encoder_state_destroy(state);
        return WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED;
    }

    state->info = png_create_info_struct(state->png);
    if (state->info == NULL) {
        watermark_png_set_error_message(error_message,
                                        error_message_capacity,
                                        "Not enough memory to create the PNG metadata structure.");
        watermark_png_encoder_state_destroy(state);
        return WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED;
    }

    png_set_write_fn(state->png, state, watermark_png_write_callback, watermark_png_flush_callback);
    png_set_IHDR(state->png,
                 state->info,
                 (png_uint_32)width,
                 (png_uint_32)height,
                 bit_depth,
                 color_type,
                 PNG_INTERLACE_NONE,
                 PNG_COMPRESSION_TYPE_BASE,
                 PNG_FILTER_TYPE_BASE);
    if (icc_data != NULL && icc_size != 0) {
        png_set_iCCP(state->png,
                     state->info,
                     "Watermark RGB",
                     PNG_COMPRESSION_TYPE_BASE,
                     (png_const_bytep)icc_data,
                     (png_uint_32)icc_size);
    }
    png_set_compression_level(state->png, compression_level);
    if (has_explicit_filter != 0) {
        png_set_filter(state->png, PNG_FILTER_TYPE_BASE, filter_mask);
    }

    /* png_set_swap only enables the transform after the IHDR bit depth is known. */
    png_write_info(state->png, state->info);

    if (bit_depth == 16 && watermark_png_is_little_endian()) {
#if defined(PNG_WRITE_SWAP_SUPPORTED)
        png_set_swap(state->png);
#else
        watermark_png_set_error_message(
            error_message,
            error_message_capacity,
            "This libpng build cannot convert 16-bit PNG samples to network byte order.");
        watermark_png_encoder_state_destroy(state);
        return WATERMARK_PNG_ENCODE_STATUS_UNSUPPORTED_PIXEL_FORMAT;
#endif
    }

    {
        size_t row_index;
        for (row_index = 0; row_index < height; ++row_index) {
            png_bytep row = (png_bytep)(pixels + (row_index * row_stride));
            png_write_row(state->png, row);
        }
    }
    png_write_end(state->png, state->info);

    completed_data         = state->output_data;
    completed_size         = state->output_size;
    state->output_data     = NULL;
    state->output_size     = 0;
    state->output_capacity = 0;
    watermark_png_encoder_state_destroy(state);

    if (completed_data == NULL || completed_size == 0) {
        free(completed_data);
        watermark_png_set_error_message(
            error_message, error_message_capacity, "PNG compression produced no output.");
        return WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED;
    }

    *output_data = completed_data;
    *output_size = completed_size;
    return WATERMARK_PNG_ENCODE_STATUS_SUCCESS;
}

void watermark_png_encoded_buffer_free(unsigned char *data)
{
    free(data);
}
