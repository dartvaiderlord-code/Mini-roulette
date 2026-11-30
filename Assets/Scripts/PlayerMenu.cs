using System;
using UnityEngine;

namespace Carousel
{
    public sealed partial class Club
    {
        readonly int[] defaults =
        {
            1,
            'R',
            'F', 'Q', 'E', 'B', PlayControls.Escape, PlayControls.F11
        };
        readonly string[] actions =
        {
            "Спуск",
            "Прокрутка",
            "Прицелиться в себя", "Наклон влево", "Наклон вправо", "Магазин", "Меню", "Полный экран"
        };
        readonly int[] keys = new int[8];
        int volume = 85, speakerVolume = 100, sensitivity = 100, fov = 72, binding = -1, spinSequence;
        bool controlsPanel, options, captured, selfAim;
        float allowInputAt;
        bool LiveView => table != null && table.phase == "match" && table.Find(me).alive;

        static readonly int[] Rates = { 30, 60, 120, 144, 165, 180, 240, 480, 0 };
        int rateIndex;
        void ApplyRate()
        {
            int fps = Rates[rateIndex];
#if CAROUSEL_PORTABLE
            Raylib_cs.Raylib.SetTargetFPS(fps);
#else
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = fps == 0 ? -1 : fps;
#endif
        }

        void LoadControls()
        {
            for (int i = 0; i < keys.Length; i++)
            {
                int value = PlayerPrefs.GetInt("action" + i);
                int key = value == 0 ? defaults[i] : value;
                // Older profiles could already use Q, E or B for another action.
                if (Array.IndexOf(keys, key, 0, i) >= 0)
                    key = Array.Find(defaults, k => Array.IndexOf(keys,k,0,i) < 0 && Array.IndexOf(defaults,k) <= i);
                keys[i] = key;
            }

            int s = PlayerPrefs.GetInt("sensitivity"), f = PlayerPrefs.GetInt("fov");
            sensitivity = Limit(s == 0 ? 100 : s, 20, 250);
            fov = Limit(f == 0 ? 72 : f, 50, 105);
            rateIndex = Array.IndexOf(Rates, PlayerPrefs.GetInt("fps", 60));
            if (rateIndex < 0) rateIndex = 1;
            ApplyRate();
            volume = Limit(PlayerPrefs.GetInt("volume", 85), 0, 100);
            speakerVolume = Limit(PlayerPrefs.GetInt("speakerVolume", 100), 0, 100);
            AudioListener.volume = volume / 100f;
            Screen.fullScreen = PlayerPrefs.GetInt("fullscreen", Screen.fullScreen ? 1 : 0) != 0;
            stage.FieldOfView = fov;
        }

        static int Limit(int value, int min, int max) => Math.Min(max, Math.Max(min, value));
        void SaveControls()
        {
            for (int i = 0; i < keys.Length; i++)
                PlayerPrefs.SetInt("action" + i, keys[i]);
            PlayerPrefs.SetInt("sensitivity", sensitivity);
            PlayerPrefs.SetInt("fov", fov);
            ApplyRate();
            PlayerPrefs.SetInt("fps", Rates[rateIndex]);
            PlayerPrefs.SetInt("volume", volume);
            PlayerPrefs.SetInt("speakerVolume", speakerVolume);
            radioNoise.volume = speakerVolume / 100f;
            AudioListener.volume = volume / 100f;
            PlayerPrefs.Save();
            stage.FieldOfView = fov;
        }

        void ToggleFullscreen()
        {
            bool next = !Screen.fullScreen;
            Screen.fullScreen = next;
            PlayerPrefs.SetInt("fullscreen", next ? 1 : 0);
            PlayerPrefs.Save();
        }

        void Settings(bool open)
        {
            options = open;
            controlsPanel = false;
            radioPanel = false;
            binding = -1;
            allowInputAt = Time.realtimeSinceStartup + .18f;
            if (!open)
                SaveControls();
            Grab(false);
        }

        void Grab(bool value)
        {
            if (captured == value)
                return;
            captured = value;
            PlayControls.Capture(value);
        }

        void Update()
        {
            stage.AimingAtSelf = false;
            PollLink();
            TickRadio();
            if (options && binding >= 0)
            {
                if (Time.realtimeSinceStartup < allowInputAt) return;
                int code = PlayControls.NewBinding();
                if (code != 0)
                {
                    int duplicate = Array.IndexOf(keys, code);
                    if (duplicate >= 0)
                        keys[duplicate] = keys[binding];
                    keys[binding] = code;
                    binding = -1;
                    SaveControls();
                }

                return;
            }

            bool editingName = shop && Goods[chosen].id == "book";
            if (!editingName && PlayControls.Key(keys[7]) && (captured || keys[7] > 3)) ToggleFullscreen();
            if (captured && !PlayControls.Focused)
                Settings(true);
            if (shop && (PlayControls.Key(PlayControls.Escape) || keys[6]>3 && PlayControls.Key(keys[6]) && Goods[chosen].id!="book"))
            {
                shop = false;
                return;
            }
            if (LiveView && !options && table.mode == "madness" && PlayControls.Key(keys[5]) && (!shop || Goods[chosen].id != "book" && keys[5]>3))
            {
                shop = !shop;
                Grab(false);
                allowInputAt = Time.realtimeSinceStartup + .2f;
            }
            bool menuKey = PlayControls.Key(keys[6]) && (captured || keys[6] > 3 && (options || keys[6] == PlayControls.Escape));
            if (!shop && (menuKey || options && PlayControls.Key(PlayControls.Escape)))
            {
                if (controlsPanel) controlsPanel = false;
                else
                    Settings(!options);
                return;
            }

            bool play = LiveView && !shop && !options && PlayControls.Focused;
            int lean = play && captured && table.mode == "madness" && table.global != "freeze" && !table.Find(me).frozen
                ? (PlayControls.Key(keys[4], true) ? 1 : 0) - (PlayControls.Key(keys[3], true) ? 1 : 0) : 0;
            if (lean != sentLean)
            {
                sentLean = lean;
                if (LiveView && table.mode == "madness")
                    link.Send(new Command { type = "lean", lean = lean });
            }
            if (!play)
            {
                Grab(false);
                selfAim = false;
                return;
            }

            if (!captured)
            {
                Grab(true);
                allowInputAt = Time.realtimeSinceStartup + .18f;
                return;
            }

            PlayControls.Delta(out float dx, out float dy);
            stage.Look(dx * .00145f * sensitivity, dy * .00145f * sensitivity);
            selfAim = PlayControls.Key(keys[2], true);
            stage.AimingAtSelf = selfAim;
            target = selfAim ? me : stage.AimedSeat();
            if (pending || table.turn != me || Time.realtimeSinceStartup < allowInputAt || stage.Acting)
                return;
            if (PlayControls.Key(keys[1]) && !stage.Turning)
            {
                if (table.independentSpin)
                    Action("spin");
                else
                {
                    spin = true;
                    stage.Twirl();
                }
            }
            else if (PlayControls.Key(keys[0]))
                Action("move");
        }

        void ControlsUI()
        {
            float x=(width-490)/2, y=(height-494)/2;
            Panel(x,y,490,494);
            Fill(x+2,y+2,486,56,Sea);
            Label(x+22,y+6,442,44,"Управление",25,Paper,true);
            for (int i = 0; i < keys.Length; i++)
            {
                float row = y + 75 + i * 43;
                Label(x + 23, row, 260, 36, actions[i], 17);
                if (Button(x + 287, row, 180, 35, binding == i ? "Нажмите кнопку…" : PlayControls.Name(keys[i]), binding == i ? Vermilion : Sea))
                {
                    binding = i;
                    allowInputAt = Time.realtimeSinceStartup + .16f;
                }
            }

            if (Button(x+23,y+428,210,42,"Назад",Muted))
            {
                binding=-1;
                controlsPanel=false;
            }
            if (Button(x+246,y+428,221,42,"По умолчанию",Sea))
            {
                Array.Copy(defaults,keys,keys.Length);
                binding=-1;
                SaveControls();
            }
        }

        void OptionsUI()
        {
            float x = (width - 490) / 2, y = (height - 584) / 2;
            Panel(x, y, 490, 584);
            Fill(x + 2, y + 2, 486, 56, Sea);
            Label(x + 22, y + 6, 442, 44, "Настройки", 25, Paper, true);
            if (Button(x+23,y+72,444,40,"Управление")) controlsPanel=true;
            Stepper("Чувствительность", sensitivity + " %", y + 127, 10, 20, 250, ref sensitivity);
            Stepper("Поле зрения", fov + "°", y + 174, 5, 50, 105, ref fov);
            Stepper("Общая громкость", volume + " %", y + 221, 5, 0, 100, ref volume);
            Stepper("Громкость колонки", speakerVolume + " %", y + 268, 5, 0, 100, ref speakerVolume);
            Label(x + 23, y + 316, 230, 36, "Режим экрана · " + PlayControls.Name(keys[7]), 17);
            if (Button(x + 251, y + 316, 216, 35, Screen.fullScreen ? "Полный экран" : "В окне"))
                ToggleFullscreen();
            Stepper("Лимит FPS", Rates[rateIndex] == 0 ? "Без лимита" : Rates[rateIndex].ToString(), y + 363, 1, 0, Rates.Length-1, ref rateIndex);
            ToggleMild(x + 23, y + 412);
            if (Button(x + 285, y + 412, 182, 31, "По умолчанию", Muted))
            {
                Array.Copy(defaults, keys, keys.Length);
                sensitivity = 100;
                fov = 72;
                volume = 85;
                speakerVolume = 100;
                rateIndex = 1;
                binding = -1;
                SaveControls();
            }

            if (table?.radio != null && Button(x + 23, y + 462, 444, 36, "Колонка  ·  " + RadioModeName(table.radio.mode)))
            {
                radioPanel = true;
                binding = -1;
            }
            if (Button(x + 23, y + 522, 218, 44, table == null ? "Назад" : "Продолжить", Sea))
                Settings(false);
            if (table != null && Button(x + 251, y + 522, 216, 44, "Покинуть комнату", Vermilion))
            {
                Settings(false);
                Leave();
            }

            void Stepper(string title, string value, float row, int stepSize, int min, int max, ref int setting)
            {
                Label(x + 23, row, 230, 36, title, 17);
                if (Button(x + 247, row, 45, 35, "−", Muted, setting > min))
                {
                    setting = Limit(setting - stepSize, min, max);
                    SaveControls();
                }

                Label(x + 296, row, 115, 35, value, 19, Dark, true, TextAnchor.MiddleCenter);
                if (Button(x + 420, row, 47, 35, "+", Muted, setting < max))
                {
                    setting = Limit(setting + stepSize, min, max);
                    SaveControls();
                }
            }
        }

        void ViewHUD()
        {
            bool own = table.turn == me;
            if (table.mode == "madness") WalletHUD(true);
            Fill(22, 20, 300, 64, Dark);
            Label(36, 25, 266, 22, "КАРУСЕЛЬ  /  РАУНД " + table.round, 15, Gold, true);
            Label(36, 48, 270, 27, own ? "Ваш ход" : "Ход соперника", 20, Paper, true);
            if (table.Find(me).wounded) Label(36,118,300,26,"Ранение корпуса · 1 / 2",17,Paper,true);
            float cx = width / 2, cy = height / 2;
            int color = !stage.Hidden && target != 0 && own ? Gold : Paper;
            Fill(cx - 9, cy - 1, 5, 2, color);
            Fill(cx + 4, cy - 1, 5, 2, color);
            Fill(cx - 1, cy - 9, 2, 5, color);
            Fill(cx - 1, cy + 4, 2, 5, color);
            if (!stage.Hidden && target != 0)
                Label(cx - 150, cy + 11, 300, 27, selfAim ? "Ты" : target == Stage.BombTarget ? "Таймер" : target == Stage.LampTarget ? "Люстра" : target == Stage.SpeakerTarget ? "Колонка" : table.Find(target)?.name, 17, Paper, true, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(notice))
                Label(36, 93, width - 72, 28, notice, 15, Paper);
        }
    }
}
