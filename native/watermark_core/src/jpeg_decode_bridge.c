#include "jpeg_decode_bridge.h"

#include <setjmp.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>

#include "jerror.h"
#include "jpeglib.h"

#define WATERMARK_JPEG_RGB_COMPONENTS 3

typedef struct WatermarkJpegErrorManager {
    jmp_buf               jump_buffer;
    struct jpeg_error_mgr base;
    char                  message[JMSG_LENGTH_MAX];
} WatermarkJpegErrorManager;

struct WatermarkJpegDecoderState {
    struct jpeg_decompress_struct decompressor;
    WatermarkJpegErrorManager     error_manager;
    int                           is_created;
    int                           is_finished;
    size_t                        width;
    size_t                        height;
    size_t                        row_stride;
    unsigned char                *icc_data;
    size_t                        icc_size;
};

static void watermark_jpeg_set_error_message(char       *destination,
                                             size_t      destination_capacity,
                                             const char *message)
{
    size_t message_length = 0;

    if (destination == NULL || destination_capacity == 0) {
        return;
    }

    if (message == NULL || message[0] == '\0') {
        message = "JPEG decoder failed.";
    }

    while (message[message_length] != '\0' && message_length + 1 < destination_capacity) {
        ++message_length;
    }

    memcpy(destination, message, message_length);
    destination[message_length] = '\0';
}

static void watermark_jpeg_error_exit(j_common_ptr decompressor)
{
    WatermarkJpegErrorManager *error_manager =
        (WatermarkJpegErrorManager *)((unsigned char *)decompressor->err
                                      - offsetof(WatermarkJpegErrorManager, base));

    (*decompressor->err->format_message)(decompressor, error_manager->message);
    longjmp(error_manager->jump_buffer, 1);
}

static WatermarkJpegDecodeStatus
watermark_jpeg_reject_unsupported_format(WatermarkJpegDecoderState *state,
                                         char                      *error_message,
                                         size_t                     error_message_capacity,
                                         const char                *message)
{
    watermark_jpeg_set_error_message(error_message, error_message_capacity, message);
    watermark_jpeg_decoder_destroy(state);
    return WATERMARK_JPEG_DECODE_STATUS_UNSUPPORTED_PIXEL_FORMAT;
}

static WatermarkJpegDecodeStatus
watermark_jpeg_decoder_open_core(FILE                       *file_input,
                                 const unsigned char        *memory_input,
                                 size_t                      memory_input_size,
                                 size_t                      target_long_edge,
                                 WatermarkJpegDecoderState **state_out,
                                 char                       *error_message,
                                 size_t                      error_message_capacity)
{
    WatermarkJpegDecoderState *state;
    JOCTET                    *icc_data = NULL;
    unsigned int               icc_size = 0;

    if (state_out == NULL) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG decoder output state is required.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    *state_out = NULL;

    if (file_input == NULL && (memory_input == NULL || memory_input_size == 0)) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG input stream is not available.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    state = (WatermarkJpegDecoderState *)calloc(1, sizeof(WatermarkJpegDecoderState));
    if (state == NULL) {
        watermark_jpeg_set_error_message(error_message,
                                         error_message_capacity,
                                         "Not enough memory to initialize the JPEG decoder.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    if (setjmp(state->error_manager.jump_buffer) != 0) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, state->error_manager.message);
        watermark_jpeg_decoder_destroy(state);
        return WATERMARK_JPEG_DECODE_STATUS_INVALID_IMAGE;
    }

    state->decompressor.err              = jpeg_std_error(&state->error_manager.base);
    state->error_manager.base.error_exit = watermark_jpeg_error_exit;
    jpeg_create_decompress(&state->decompressor);
    state->is_created = 1;

    if (file_input != NULL) {
        jpeg_stdio_src(&state->decompressor, file_input);
    } else {
        jpeg_mem_src(&state->decompressor,
                     (const unsigned char *)memory_input,
                     (unsigned long)memory_input_size);
    }
    jpeg_save_markers(&state->decompressor, JPEG_APP0 + 2, 0xFFFF);

    if (jpeg_read_header(&state->decompressor, TRUE) != JPEG_HEADER_OK) {
        watermark_jpeg_set_error_message(error_message,
                                         error_message_capacity,
                                         "The input does not contain a complete JPEG image.");
        watermark_jpeg_decoder_destroy(state);
        return WATERMARK_JPEG_DECODE_STATUS_INVALID_IMAGE;
    }

    if (state->decompressor.data_precision != 8) {
        return watermark_jpeg_reject_unsupported_format(
            state,
            error_message,
            error_message_capacity,
            "Only 8-bit JPEG input is supported in Phase 8.3.");
    }

    switch (state->decompressor.jpeg_color_space) {
        case JCS_GRAYSCALE:
        case JCS_RGB:
        case JCS_YCbCr:
            break;
        default:
            return watermark_jpeg_reject_unsupported_format(
                state,
                error_message,
                error_message_capacity,
                "CMYK, YCCK, and unknown JPEG color models are not supported in Phase 8.3.");
    }

    state->decompressor.out_color_space = JCS_RGB;
    if (target_long_edge > 0) {
        const size_t input_width     = (size_t)state->decompressor.image_width;
        const size_t input_height    = (size_t)state->decompressor.image_height;
        const size_t input_long_edge = input_width > input_height ? input_width : input_height;
        const int    denominators[]  = {8, 4, 2, 1};
        for (size_t index = 0; index < sizeof(denominators) / sizeof(denominators[0]); ++index) {
            state->decompressor.scale_num   = 1;
            state->decompressor.scale_denom = denominators[index];
            jpeg_calc_output_dimensions(&state->decompressor);
            const size_t output_width  = (size_t)state->decompressor.output_width;
            const size_t output_height = (size_t)state->decompressor.output_height;
            const size_t output_long_edge =
                output_width > output_height ? output_width : output_height;
            if (output_long_edge >= target_long_edge || denominators[index] == 1
                || input_long_edge <= target_long_edge) {
                break;
            }
        }
    }

    if (!jpeg_start_decompress(&state->decompressor)) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG decompression could not be started.");
        watermark_jpeg_decoder_destroy(state);
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    if (state->decompressor.output_width == 0 || state->decompressor.output_height == 0
        || state->decompressor.output_components != WATERMARK_JPEG_RGB_COMPONENTS) {
        watermark_jpeg_set_error_message(error_message,
                                         error_message_capacity,
                                         "JPEG decoder did not produce an RGB pixel layout.");
        watermark_jpeg_decoder_destroy(state);
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    state->width  = (size_t)state->decompressor.output_width;
    state->height = (size_t)state->decompressor.output_height;
    if (state->width > ((size_t)-1) / WATERMARK_JPEG_RGB_COMPONENTS) {
        watermark_jpeg_set_error_message(error_message,
                                         error_message_capacity,
                                         "JPEG output row size exceeds the native address space.");
        watermark_jpeg_decoder_destroy(state);
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    state->row_stride = state->width * WATERMARK_JPEG_RGB_COMPONENTS;

    if (jpeg_read_icc_profile(&state->decompressor, &icc_data, &icc_size)) {
        if (icc_data != NULL && icc_size > 0) {
            state->icc_data = (unsigned char *)icc_data;
            state->icc_size = (size_t)icc_size;
        } else {
            free(icc_data);
        }
    }

    *state_out = state;
    return WATERMARK_JPEG_DECODE_STATUS_SUCCESS;
}

WatermarkJpegDecodeStatus watermark_jpeg_decoder_open(FILE                       *input,
                                                      size_t                      target_long_edge,
                                                      WatermarkJpegDecoderState **state_out,
                                                      char                       *error_message,
                                                      size_t error_message_capacity)
{
    return watermark_jpeg_decoder_open_core(
        input, NULL, 0, target_long_edge, state_out, error_message, error_message_capacity);
}

WatermarkJpegDecodeStatus watermark_jpeg_decoder_open_memory(const unsigned char *input,
                                                             size_t               input_size,
                                                             size_t               target_long_edge,
                                                             WatermarkJpegDecoderState **state_out,
                                                             char  *error_message,
                                                             size_t error_message_capacity)
{
    return watermark_jpeg_decoder_open_core(NULL,
                                            input,
                                            input_size,
                                            target_long_edge,
                                            state_out,
                                            error_message,
                                            error_message_capacity);
}

void watermark_jpeg_decoder_destroy(WatermarkJpegDecoderState *state)
{
    if (state == NULL) {
        return;
    }

    free(state->icc_data);
    if (state->is_created) {
        jpeg_destroy_decompress(&state->decompressor);
    }

    free(state);
}

size_t watermark_jpeg_decoder_width(const WatermarkJpegDecoderState *state)
{
    return state == NULL ? 0 : state->width;
}

size_t watermark_jpeg_decoder_height(const WatermarkJpegDecoderState *state)
{
    return state == NULL ? 0 : state->height;
}

size_t watermark_jpeg_decoder_row_stride(const WatermarkJpegDecoderState *state)
{
    return state == NULL ? 0 : state->row_stride;
}

const unsigned char *watermark_jpeg_decoder_icc_data(const WatermarkJpegDecoderState *state)
{
    return state == NULL ? NULL : state->icc_data;
}

size_t watermark_jpeg_decoder_icc_size(const WatermarkJpegDecoderState *state)
{
    return state == NULL ? 0 : state->icc_size;
}

WatermarkJpegDecodeStatus watermark_jpeg_decoder_read(WatermarkJpegDecoderState *state,
                                                      unsigned char             *destination,
                                                      size_t destination_row_stride,
                                                      char  *error_message,
                                                      size_t error_message_capacity)
{
    if (state == NULL || destination == NULL) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG pixel output storage is not available.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    if (state->is_finished) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG decoder output has already been read.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    if (destination_row_stride < state->row_stride) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG pixel output row stride is too small.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    if (setjmp(state->error_manager.jump_buffer) != 0) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, state->error_manager.message);
        return WATERMARK_JPEG_DECODE_STATUS_INVALID_IMAGE;
    }

    while (state->decompressor.output_scanline < state->decompressor.output_height) {
        JSAMPROW row =
            destination + ((size_t)state->decompressor.output_scanline * destination_row_stride);

        if (jpeg_read_scanlines(&state->decompressor, &row, 1) != 1) {
            watermark_jpeg_set_error_message(
                error_message,
                error_message_capacity,
                "JPEG decompression stopped before all pixel rows were read.");
            return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
        }
    }

    if (!jpeg_finish_decompress(&state->decompressor)) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG decompression could not be finalized.");
        return WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED;
    }

    state->is_finished = 1;
    return WATERMARK_JPEG_DECODE_STATUS_SUCCESS;
}
