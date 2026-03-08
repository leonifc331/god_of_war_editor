#version 330 core

out float FragColor;

uniform float uSelectionId; // 1.0 for selected, 0.0 for not

void main()
{
    FragColor = uSelectionId;
}
