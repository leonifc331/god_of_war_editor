using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Systems;

/// Framebuffer wrapper for rendering editor viewports.
/// Each editor tab gets its own instance.
public class EditorViewport : IDisposable
{
    private int _framebuffer;
    private int _colorTexture;
    private int _depthBuffer;
    private int _width;
    private int _height;
    private bool _initialized;

    private int _selectionFbo;
    private int _selectionTexture;
    private int _selectionDepthBuffer;
    private bool _selectionBufferInitialized;

    public int Width => _width;
    public int Height => _height;
    public int ColorTexture => _colorTexture;
    public int SelectionTexture => _selectionTexture;
    public int MainFramebuffer => _framebuffer;

    public int BeginRender(int width, int height)
    {
        if (width <= 0 || height <= 0) return 0;

        if (!_initialized || width != _width || height != _height)
        {
            Initialize(width, height);
        }

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        GL.Viewport(0, 0, _width, _height);

        var bg = EditorConfig.Instance.BackgroundColor;
        GL.ClearColor(bg.X, bg.Y, bg.Z, bg.W);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        GL.Enable(EnableCap.DepthTest);
        GL.DepthFunc(DepthFunction.Less);

        return _colorTexture;
    }

    public void EndRender()
    {
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.ClearColor(0.0f, 0.0f, 0.0f, 1.0f);
    }

    public void BeginSelectionPass()
    {
        if (!_selectionBufferInitialized) return;

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _selectionFbo);
        GL.Viewport(0, 0, _width, _height);

        GL.ClearColor(0.0f, 0.0f, 0.0f, 0.0f);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        GL.Enable(EnableCap.DepthTest);
        GL.DepthFunc(DepthFunction.Less);
    }

    public void EndSelectionPass()
    {
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        GL.Viewport(0, 0, _width, _height);
    }

    private void Initialize(int width, int height)
    {
        Cleanup();

        _width = width;
        _height = height;

        GL.GenFramebuffers(1, out _framebuffer);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);

        GL.GenTextures(1, out _colorTexture);
        GL.BindTexture(TextureTarget.Texture2D, _colorTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba,
            width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, _colorTexture, 0);

        GL.GenRenderbuffers(1, out _depthBuffer);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depthBuffer);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Depth24Stencil8, width, height);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
            RenderbufferTarget.Renderbuffer, _depthBuffer);

        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != FramebufferErrorCode.FramebufferComplete)
            throw new Exception($"Framebuffer incomplete: {status}");

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _initialized = true;

        InitializeSelectionBuffer(width, height);
    }

    private void InitializeSelectionBuffer(int width, int height)
    {
        if (_selectionBufferInitialized)
        {
            GL.DeleteTexture(_selectionTexture);
            GL.DeleteRenderbuffer(_selectionDepthBuffer);
            GL.DeleteFramebuffer(_selectionFbo);
        }

        GL.GenFramebuffers(1, out _selectionFbo);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _selectionFbo);

        GL.GenTextures(1, out _selectionTexture);
        GL.BindTexture(TextureTarget.Texture2D, _selectionTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8,
            width, height, 0, PixelFormat.Red, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, _selectionTexture, 0);

        GL.GenRenderbuffers(1, out _selectionDepthBuffer);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _selectionDepthBuffer);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, width, height);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
            RenderbufferTarget.Renderbuffer, _selectionDepthBuffer);

        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != FramebufferErrorCode.FramebufferComplete)
            throw new Exception($"Selection framebuffer incomplete: {status}");

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _selectionBufferInitialized = true;
    }

    private void Cleanup()
    {
        if (_initialized)
        {
            GL.DeleteTexture(_colorTexture);
            GL.DeleteRenderbuffer(_depthBuffer);
            GL.DeleteFramebuffer(_framebuffer);
            _initialized = false;
        }
        if (_selectionBufferInitialized)
        {
            GL.DeleteTexture(_selectionTexture);
            GL.DeleteRenderbuffer(_selectionDepthBuffer);
            GL.DeleteFramebuffer(_selectionFbo);
            _selectionBufferInitialized = false;
        }
    }

    public void Dispose()
    {
        Cleanup();
        GC.SuppressFinalize(this);
    }
}
