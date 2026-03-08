#version 330 core

in vec2 TexCoord;
out vec4 FragColor;

uniform sampler2D uColorTexture;      // Main scene color
uniform sampler2D uSelectionTexture;  // Selection ID buffer (R8)
uniform vec2 uTexelSize;              // 1.0 / resolution
uniform vec4 uOutlineColor;           // Outline color (orange)
uniform float uOutlineWidth;          // Outline thickness in pixels

void main()
{
    vec4 sceneColor = texture(uColorTexture, TexCoord);

    // Sample selection ID in 3x3 neighborhood for edge detection
    float samples[9];
    int idx = 0;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 offset = vec2(float(x), float(y)) * uTexelSize * uOutlineWidth;
            samples[idx++] = texture(uSelectionTexture, TexCoord + offset).r;
        }
    }

    // Sobel edge detection on selection mask
    // Horizontal kernel: [-1 0 1; -2 0 2; -1 0 1]
    float gx = samples[0] + 2.0*samples[3] + samples[6]
             - samples[2] - 2.0*samples[5] - samples[8];
    // Vertical kernel: [-1 -2 -1; 0 0 0; 1 2 1]
    float gy = samples[0] + 2.0*samples[1] + samples[2]
             - samples[6] - 2.0*samples[7] - samples[8];

    float edge = sqrt(gx*gx + gy*gy);

    // Draw outline only where edge is detected
    // The center sample is selected (samples[4] > 0) or we are at an edge
    float outlineStrength = clamp(edge, 0.0, 1.0);

    // Blend outline with scene - only draw on edges outside the selection
    FragColor = mix(sceneColor, uOutlineColor, outlineStrength);
}
