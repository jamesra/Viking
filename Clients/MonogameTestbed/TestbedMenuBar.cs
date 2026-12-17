using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MonogameTestbed
{
    /// <summary>
    /// Screen-space Test | Settings | Help strip drawn over the game.
    /// Works with DesktopGL/SDL without a native OS menu.
    /// </summary>
    sealed class TestbedMenuBar
    {
        private const int BaseHeight = 28;
        private const float BaseMenuScale = 0.22f;

        /// <summary>
        /// Current strip height in pixels. Grows with the viewport (see <see cref="MonoTestbed.HudSizeFactorFor"/>) so
        /// the menu is not a hairline when the window is maximised on a high-resolution display.
        /// </summary>
        public int Height { get; private set; } = BaseHeight;

        private float _sizeFactor = 1f;
        private float _textScale = BaseMenuScale;

        enum OpenMenu
        {
            None,
            Test,
            Settings,
            SettingsChoices
        }

        private readonly MonoTestbed _game;
        private OpenMenu _open = OpenMenu.None;
        private MouseState _prevMouse;
        private bool _mouseSeen;
        private KeyboardState _prevKeyboard;
        private bool _keyboardSeen;

        private Rectangle _testItemBounds;
        private Rectangle _settingsItemBounds;
        private Rectangle _helpItemBounds;
        private readonly List<(Rectangle Bounds, TestMode Mode)> _testDropdownItems = [];
        private readonly List<(Rectangle Bounds, TestSettingItem Item, int Index)> _settingsDropdownItems = [];
        private readonly List<(Rectangle Bounds, TestSettingItem Item)> _settingsChoiceItems = [];
        private int _settingsChoiceParentIndex = -1;

        public TestbedMenuBar(MonoTestbed game)
        {
            _game = game;
        }

        /// <summary>
        /// True when a dropdown is open or the pointer is over the menu strip — callers should not pass
        /// clicks through to the active test.
        /// </summary>
        public bool CapturesInput { get; private set; }

        /// <summary>
        /// Processes clicks and Escape. Call before the active test's Update when the menu is enabled.
        /// </summary>
        public void Update(IReadOnlyDictionary<TestMode, IGraphicsTest> tests, TestMode currentMode)
        {
            MouseState mouse = Mouse.GetState();
            KeyboardState keyboard = Keyboard.GetState();
            bool leftPressed = mouse.LeftButton == ButtonState.Pressed;
            bool leftClicked = leftPressed && (!_mouseSeen || _prevMouse.LeftButton != ButtonState.Pressed);
            bool escapePressed = keyboard.IsKeyDown(Keys.Escape)
                && (!_keyboardSeen || !_prevKeyboard.IsKeyDown(Keys.Escape));
            bool helpHotkey = IsHelpHotkey(keyboard) && (!_keyboardSeen || !IsHelpHotkey(_prevKeyboard));

            int vpWidth = Math.Max(1, _game.GraphicsDevice.Viewport.Width);
            tests.TryGetValue(currentMode, out IGraphicsTest current);
            ITestSettings settingsTarget = current as ITestSettings;
            Layout(vpWidth, _game.GraphicsDevice.Viewport.Height, tests, settingsTarget);

            Point p = new(mouse.X, mouse.Y);
            bool overBar = p.Y >= 0 && p.Y < Height && p.X >= 0 && p.X < vpWidth;
            bool overTestDrop = _open == OpenMenu.Test && _testDropdownItems.Any(i => i.Bounds.Contains(p));
            bool overSettingsDrop = (_open == OpenMenu.Settings || _open == OpenMenu.SettingsChoices)
                && _settingsDropdownItems.Any(i => i.Bounds.Contains(p));
            bool overSettingsChoices = _open == OpenMenu.SettingsChoices
                && _settingsChoiceItems.Any(i => i.Bounds.Contains(p));
            CapturesInput = overBar || overTestDrop
                || overSettingsDrop || overSettingsChoices || _open != OpenMenu.None;

            if (helpHotkey)
            {
                _open = OpenMenu.None;
                _game.ShowHotkeyHelp();
            }
            else if (escapePressed && _open != OpenMenu.None)
            {
                _open = OpenMenu.None;
            }
            else if (leftClicked)
            {
                if (_testItemBounds.Contains(p))
                {
                    _open = _open == OpenMenu.Test ? OpenMenu.None : OpenMenu.Test;
                }
                else if (_settingsItemBounds.Contains(p))
                {
                    _open = (_open == OpenMenu.Settings || _open == OpenMenu.SettingsChoices)
                        ? OpenMenu.None
                        : OpenMenu.Settings;
                    _settingsChoiceParentIndex = -1;
                }
                else if (_helpItemBounds.Contains(p))
                {
                    _open = OpenMenu.None;
                    _game.ShowHotkeyHelp();
                }
                else if (_open == OpenMenu.Test)
                {
                    bool hitItem = false;
                    foreach (var item in _testDropdownItems)
                    {
                        if (!item.Bounds.Contains(p))
                            continue;

                        hitItem = true;
                        _open = OpenMenu.None;
                        _game.SwitchToTest(item.Mode);
                        break;
                    }

                    if (!hitItem && !overBar)
                        _open = OpenMenu.None;
                }
                else if (_open == OpenMenu.Settings || _open == OpenMenu.SettingsChoices)
                {
                    HandleSettingsClick(p, overBar);
                }
                else if (!overBar)
                {
                    _open = OpenMenu.None;
                }
            }
            else if (_open == OpenMenu.Settings || _open == OpenMenu.SettingsChoices)
            {
                foreach (var item in _settingsDropdownItems)
                {
                    if (item.Item.Children.Count == 0 || !item.Bounds.Contains(p))
                        continue;

                    _settingsChoiceParentIndex = item.Index;
                    _open = OpenMenu.SettingsChoices;
                    break;
                }
            }

            _prevMouse = mouse;
            _mouseSeen = true;
            _prevKeyboard = keyboard;
            _keyboardSeen = true;
        }

        private void HandleSettingsClick(Point p, bool overBar)
        {
            foreach (var choice in _settingsChoiceItems)
            {
                if (!choice.Bounds.Contains(p))
                    continue;

                choice.Item.Apply?.Invoke();
                _open = OpenMenu.SettingsChoices;
                return;
            }

            foreach (var setting in _settingsDropdownItems)
            {
                if (!setting.Bounds.Contains(p))
                    continue;

                if (setting.Item.Children.Count > 0)
                {
                    _settingsChoiceParentIndex = setting.Index;
                    _open = OpenMenu.SettingsChoices;
                }
                else
                {
                    setting.Item.Apply?.Invoke();
                    _open = OpenMenu.Settings;
                }
                return;
            }

            if (!overBar)
                _open = OpenMenu.None;
        }

        public void Draw(SpriteBatch spriteBatch, SpriteFont font, Texture2D whitePixel,
            IReadOnlyDictionary<TestMode, IGraphicsTest> tests, TestMode currentMode)
        {
            if (spriteBatch is null || font is null || whitePixel is null)
                return;

            int vpWidth = Math.Max(1, _game.GraphicsDevice.Viewport.Width);
            tests.TryGetValue(currentMode, out IGraphicsTest current);
            ITestSettings settingsTarget = current as ITestSettings;
            Layout(vpWidth, _game.GraphicsDevice.Viewport.Height, tests, settingsTarget);

            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);

            spriteBatch.Draw(whitePixel, new Rectangle(0, 0, vpWidth, Height), new Color(40, 40, 44));
            DrawMenuLabel(spriteBatch, font, whitePixel, "Test", _testItemBounds, _open == OpenMenu.Test);
            DrawMenuLabel(spriteBatch, font, whitePixel, "Settings", _settingsItemBounds,
                _open == OpenMenu.Settings || _open == OpenMenu.SettingsChoices);
            DrawMenuLabel(spriteBatch, font, whitePixel, "Help", _helpItemBounds, false);

            if (_open == OpenMenu.Test)
            {
                foreach (var item in _testDropdownItems)
                {
                    bool selected = item.Mode == currentMode;
                    spriteBatch.Draw(whitePixel, item.Bounds, selected ? new Color(60, 90, 140) : new Color(48, 48, 52));
                    string mark = selected ? "> " : "  ";
                    string title = tests.TryGetValue(item.Mode, out IGraphicsTest t) ? t.Title : item.Mode.ToString();
                    string text = $"{mark}{item.Mode} - {title}";
                    DrawDropdownText(spriteBatch, font, text, item.Bounds);
                }
            }

            if (_open == OpenMenu.Settings || _open == OpenMenu.SettingsChoices)
            {
                if (_settingsDropdownItems.Count == 0)
                {
                    Rectangle unavailable = new(_settingsItemBounds.X, Height, Scaled(260), Scaled(22));
                    spriteBatch.Draw(whitePixel, unavailable, new Color(48, 48, 52));
                    DrawDropdownText(spriteBatch, font, "  No settings for this test", unavailable);
                }
                else
                {
                    foreach (var setting in _settingsDropdownItems)
                    {
                        bool highlight = _open == OpenMenu.SettingsChoices
                            && setting.Index == _settingsChoiceParentIndex;
                        spriteBatch.Draw(whitePixel, setting.Bounds,
                            highlight ? new Color(60, 90, 140) : new Color(48, 48, 52));
                        string suffix = setting.Item.Children.Count > 0 ? "  >" : string.Empty;
                        DrawDropdownText(spriteBatch, font,
                            $"{SettingMark(setting.Item)} {setting.Item.Label}{suffix}",
                            setting.Bounds);
                    }
                }
            }

            if (_open == OpenMenu.SettingsChoices)
            {
                foreach (var choice in _settingsChoiceItems)
                {
                    spriteBatch.Draw(whitePixel, choice.Bounds, new Color(48, 48, 52));
                    DrawDropdownText(spriteBatch, font,
                        $"{SettingMark(choice.Item)} {choice.Item.Label}",
                        choice.Bounds);
                }
            }

            spriteBatch.End();
        }

        private static string CheckMark(bool on) => on ? "[x]" : "[ ]";

        private static string SettingMark(TestSettingItem item)
        {
            bool? isChecked = item.IsChecked?.Invoke();
            return isChecked.HasValue ? CheckMark(isChecked.Value) : "   ";
        }

        private int Scaled(int basePixels) => (int)Math.Round(basePixels * _sizeFactor);

        private void Layout(
            int vpWidth,
            int vpHeight,
            IReadOnlyDictionary<TestMode, IGraphicsTest> tests,
            ITestSettings settingsTarget)
        {
            _sizeFactor = MonoTestbed.HudSizeFactorFor(vpHeight);
            _textScale = BaseMenuScale * _sizeFactor;
            Height = Scaled(BaseHeight);

            int itemWidth = Scaled(64);
            int gap = Scaled(4);
            _testItemBounds = new Rectangle(gap, 0, itemWidth, Height);
            int settingsWidth = Scaled(88);
            _settingsItemBounds = new Rectangle(gap + itemWidth + gap, 0, settingsWidth, Height);
            _helpItemBounds = new Rectangle(_settingsItemBounds.Right + gap, 0, itemWidth, Height);

            _testDropdownItems.Clear();
            _settingsDropdownItems.Clear();
            _settingsChoiceItems.Clear();

            int rowHeight = Scaled(22);
            int dropWidth = Math.Min(Scaled(480), Math.Max(Scaled(280), vpWidth / 2));
            int y = Height;
            foreach (TestMode mode in tests.Keys.OrderBy(m => m.ToString()))
            {
                _testDropdownItems.Add((new Rectangle(_testItemBounds.X, y, dropWidth, rowHeight), mode));
                y += rowHeight;
            }

            IReadOnlyList<TestSettingItem> settings = settingsTarget?.GetSettings() ?? [];
            int settingsWidthPixels = Scaled(300);
            int settingsY = Height;
            for (int i = 0; i < settings.Count; i++)
            {
                _settingsDropdownItems.Add((
                    new Rectangle(_settingsItemBounds.X, settingsY, settingsWidthPixels, rowHeight),
                    settings[i],
                    i));
                settingsY += rowHeight;
            }

            if (_settingsChoiceParentIndex >= settings.Count)
                _settingsChoiceParentIndex = -1;

            if (_settingsChoiceParentIndex >= 0)
            {
                TestSettingItem parent = settings[_settingsChoiceParentIndex];
                int choiceX = _settingsItemBounds.X + settingsWidthPixels;
                int choiceY = Height + (_settingsChoiceParentIndex * rowHeight);
                int choiceWidth = Math.Min(Scaled(420), Math.Max(Scaled(280), vpWidth - choiceX));
                foreach (TestSettingItem child in parent.Children)
                {
                    _settingsChoiceItems.Add((
                        new Rectangle(choiceX, choiceY, choiceWidth, rowHeight),
                        child));
                    choiceY += rowHeight;
                }
            }
        }

        private void DrawDropdownText(SpriteBatch spriteBatch, SpriteFont font, string text, Rectangle bounds)
        {
            text = SanitizeForSpriteFont(font, text);
            Vector2 size = font.MeasureString(text) * _textScale;
            float y = bounds.Y + (bounds.Height - size.Y) * 0.5f;
            spriteBatch.DrawString(font, text, new Vector2(bounds.X + Scaled(8), y), Color.White,
                0f, Vector2.Zero, _textScale, SpriteEffects.None, 0f);
        }

        private void DrawMenuLabel(SpriteBatch spriteBatch, SpriteFont font, Texture2D whitePixel,
            string text, Rectangle bounds, bool highlight)
        {
            if (highlight)
                spriteBatch.Draw(whitePixel, bounds, new Color(60, 90, 140));

            text = SanitizeForSpriteFont(font, text);
            Vector2 size = font.MeasureString(text) * _textScale;
            float x = bounds.X + (bounds.Width - size.X) * 0.5f;
            float y = bounds.Y + (bounds.Height - size.Y) * 0.5f;
            spriteBatch.DrawString(font, text, new Vector2(x, y), Color.White,
                0f, Vector2.Zero, _textScale, SpriteEffects.None, 0f);
        }

        /// <summary>
        /// Bitmap SpriteFonts only contain glyphs listed in the .spritefont file. Menu labels sometimes
        /// pick up en/em dashes or other Unicode from titles; replace missing glyphs so MeasureString
        /// and DrawString do not throw ArgumentException.
        /// </summary>
        private static string SanitizeForSpriteFont(SpriteFont font, string text)
        {
            if (string.IsNullOrEmpty(text) || font is null)
                return text ?? string.Empty;

            bool needsSanitize = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (!font.Characters.Contains(text[i]))
                {
                    needsSanitize = true;
                    break;
                }
            }

            if (!needsSanitize)
                return text;

            char[] chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!font.Characters.Contains(chars[i]))
                    chars[i] = '?';
            }

            return new string(chars);
        }

        private static bool IsHelpHotkey(KeyboardState keyboard)
        {
            bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
            return keyboard.IsKeyDown(Keys.OemQuestion)
                || keyboard.IsKeyDown(Keys.Divide)
                || (shift && keyboard.IsKeyDown(Keys.F1));
        }
    }
}
