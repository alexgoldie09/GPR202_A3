
import numpy as np
from PIL import Image
from pathlib import Path

# ============================================================
# Configuration
# ============================================================

TEXTURE_SIZE = 1024
OUTPUT_DIR = Path("Resource/Terrain")

SEED = 42

# Sand appearance
BASE_COLOR = np.array([194, 165, 112], dtype=np.float32)
COLOR_VARIATION = 28.0

# Noise frequency settings
GRAIN_SCALE = 0.035
DETAIL_SCALE = 0.12
MICRO_SCALE = 0.28

# Normal map strength
NORMAL_STRENGTH = 8.0


# ============================================================
# Frequency Domain Noise
# ============================================================

def generate_noise(size, frequency_scale, rng):
    """
    Generates seamless noise using frequency-domain filtering.

    FFT frequencies are periodic by construction, meaning
    the resulting texture tiles without visible seams.
    """

    # Generate random spatial noise
    noise = rng.normal(0.0, 1.0, (size, size))

    # Transform into frequency domain
    spectrum = np.fft.fft2(noise)

    # Frequency coordinates
    frequencies = np.fft.fftfreq(size)
    fx, fy = np.meshgrid(frequencies, frequencies)

    # Radial frequency
    radius = np.sqrt(fx**2 + fy**2)

    # Gaussian low-pass filter
    filter_mask = np.exp(
        -(radius / frequency_scale) ** 2
    )

    # Filter frequencies
    filtered_spectrum = spectrum * filter_mask

    # Transform back into spatial domain
    result = np.fft.ifft2(filtered_spectrum).real

    # Normalise to -1 to 1
    result -= result.mean()
    result /= result.std() + 1e-8

    return result


# ============================================================
# Sand Generation
# ============================================================

def generate_sand():
    rng = np.random.default_rng(SEED)

    size = TEXTURE_SIZE

    print("Generating sand noise...")

    # Large-scale variation
    grain_noise = generate_noise(
        size, GRAIN_SCALE, rng
    )

    # Medium-scale detail
    detail_noise = generate_noise(
        size, DETAIL_SCALE, rng
    )

    # Fine sand grain detail
    micro_noise = generate_noise(
        size, MICRO_SCALE, rng
    )

    # Combine noise layers
    height = (
        grain_noise * 0.55 +
        detail_noise * 0.30 +
        micro_noise * 0.15
    )

    # --------------------------------------------------------
    # Colour Texture
    # --------------------------------------------------------

    print("Generating sand colour texture...")

    # Subtle brightness variation
    colour_variation = (
        grain_noise * 0.55 +
        detail_noise * 0.30 +
        micro_noise * 0.15
    )

    colour_variation = colour_variation[..., None]

    colour = (
        BASE_COLOR +
        colour_variation * COLOR_VARIATION
    )

    colour = np.clip(colour, 0, 255).astype(np.uint8)

    # --------------------------------------------------------
    # Normal Map
    # --------------------------------------------------------

    print("Generating sand normal map...")

    # Calculate surface gradients
    dy, dx = np.gradient(height)

    # Construct tangent-space normal vectors
    nx = -dx * NORMAL_STRENGTH
    ny = -dy * NORMAL_STRENGTH
    nz = np.ones_like(height)

    # Normalise vectors
    length = np.sqrt(nx**2 + ny**2 + nz**2)

    nx /= length
    ny /= length
    nz /= length

    # Convert from [-1, 1] to [0, 255]
    normal = np.stack([
        nx * 0.5 + 0.5,
        ny * 0.5 + 0.5,
        nz * 0.5 + 0.5
    ], axis=-1)

    normal = np.clip(
        normal * 255, 0, 255
    ).astype(np.uint8)

    # --------------------------------------------------------
    # Save Textures
    # --------------------------------------------------------

    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)

    Image.fromarray(colour, "RGB").save(
        OUTPUT_DIR / "SandColor.png"
    )

    Image.fromarray(normal, "RGB").save(
        OUTPUT_DIR / "SandNormal.png"
    )

    print("\nTexture generation complete!")
    print(f"Colour: {OUTPUT_DIR / 'SandColor.png'}")
    print(f"Normal: {OUTPUT_DIR / 'SandNormal.png'}")


# ============================================================
# Entry Point
# ============================================================

if __name__ == "__main__":
    generate_sand()
