using System;
using System.Globalization;

namespace DesktopSnow
{
    /// Every text the user can see. One row per text, one column per language, in the order of Codes.
    /// To add a language: append it to Codes, Names and Fonts, and one entry to every row.
    static class L
    {
        public static readonly string[] Codes = { "ko", "en", "ja", "fr", "zh", "ru" };
        public static readonly string[] Names = { "한국어", "English", "日本語", "Français", "简体中文", "Русский" };
        static readonly string[] Fonts = { "Malgun Gothic", "Segoe UI", "Yu Gothic UI", "Segoe UI", "Microsoft YaHei UI", "Segoe UI" };

        static int cur = FromWindows();
        public static int Current { get { return cur; } }
        public static string Font { get { return Fonts[cur]; } }
        public static string T(string[] row) { return row[cur]; }

        /// null (nothing chosen yet) follows the display language of Windows.
        public static void Use(string code) { int i = Array.IndexOf(Codes, code); cur = i >= 0 ? i : FromWindows(); }

        static int FromWindows()
        {
            int i = Array.IndexOf(Codes, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            return i >= 0 ? i : 1; // English for everything else
        }

        // ---------------------------------------------------------------- settings window

        public static readonly string[]
            App = { "바탕화면 눈", "Desktop Snow", "デスクトップの雪", "Neige sur le bureau", "桌面飘雪", "Снег на рабочем столе" },
            Caption = { "바탕화면 눈 설정", "Desktop Snow Settings", "デスクトップの雪 - 設定", "Neige sur le bureau - Paramètres", "桌面飘雪 - 设置", "Снег на рабочем столе - Настройки" },
            Language = { "언어", "Language", "言語", "Langue", "语言", "Язык" },

            Amount = { "눈 내리는 양", "Amount of snow", "雪の量", "Quantité de neige", "雪量", "Количество снега" },
            Speed = { "눈 내리는 속도", "Falling speed", "雪の降る速さ", "Vitesse de chute", "飘落速度", "Скорость падения" },
            Height = { "눈이 쌓이는 최대 높이", "Maximum snow depth", "雪が積もる高さの上限", "Épaisseur maximale de la neige", "积雪的最大高度", "Максимальная высота сугробов" },
            Break = { "눈덩이가 부서지는 높이", "Drop height that breaks a snowball", "雪玉が砕ける高さ", "Chute qui brise une boule de neige", "雪球摔碎的高度", "Высота, с которой снежок разбивается" },
            UnitFlakes = { "개", " flakes", "個", " flocons", " 片", " шт." },
            UnitPercent = { "%", "%", "%", "\u00a0%", "%", "\u00a0%" },
            UnitPixels = { "px", " px", "px", " px", " px", " px" },

            ListTitle = { "눈이 쌓이지 않을 창", "Windows to keep free of snow", "雪を積もらせないウィンドウ", "Fenêtres sans neige", "不积雪的窗口", "Окна без снега" },
            ListNote = { "체크한 프로그램의 창에는 눈이 쌓이지 않아요.", "Snow won't settle on the programs you check.", "チェックしたアプリには雪が積もりません。", "La neige ne tient pas sur les programmes cochés.", "勾选的程序窗口上不会积雪。", "На окнах отмеченных программ снег не копится." },
            NoWindow = { "지금은 열린 창이 없어요", "No open windows right now", "開いているウィンドウはありません", "Aucune fenêtre ouverte pour l'instant", "当前没有打开的窗口", "Сейчас нет открытых окон" },
            ItemClear = { "눈이 쌓이지 않음", "kept free of snow", "雪は積もりません", "sans neige", "不积雪", "без снега" },   // read by screen readers
            ItemSnowy = { "눈이 쌓임", "snow settles", "雪が積もります", "la neige s'accumule", "会积雪", "снег копится" },

            AutoStart = { "Windows 시작 시 자동 실행", "Start with Windows", "Windows の起動時に自動実行", "Lancer au démarrage de Windows", "开机时自动启动", "Запускать вместе с Windows" },
            Reset = { "기본값으로", "Defaults", "既定値に戻す", "Par défaut", "恢复默认值", "По умолчанию" },
            TurnOff = { "눈 끄기", "Stop snow", "雪を止める", "Arrêter la neige", "停止下雪", "Выключить снег" },
            TurnOn = { "눈 켜기", "Start snow", "雪を降らせる", "Faire neiger", "开始下雪", "Включить снег" },

            StatusOn = { "이 창을 닫아도 눈은 계속 내려요", "The snow keeps falling after you close this window", "このウィンドウを閉じても雪は降り続けます", "La neige continue même si vous fermez cette fenêtre", "关闭此窗口后，雪仍会继续下", "Снег будет идти и после закрытия этого окна" },
            StatusOff = { "지금은 눈이 꺼져 있어요", "The snow is off right now", "今は雪が止まっています", "La neige est arrêtée pour l'instant", "现在没有下雪", "Сейчас снег выключен" },
            SaveFailed = { "설정을 저장할 수 없어요. 폴더 쓰기 권한을 확인해 주세요.", "Settings can't be saved. Check that the program's folder is writable.", "設定を保存できません。フォルダーの書き込み権限を確認してください。", "Enregistrement impossible. Vérifiez les droits d'écriture du dossier.", "无法保存设置，请检查文件夹的写入权限。", "Не удалось сохранить настройки. Проверьте права на запись в папку." },

        // ---------------------------------------------------------------- tray menu

            MenuSettings = { "설정...", "Settings...", "設定...", "Paramètres...", "设置...", "Настройки..." },
            MenuEco = { "절전 모드 (30fps)", "Power saver (30 fps)", "省電力モード (30fps)", "Économie d'énergie (30 ips)", "节能模式 (30 fps)", "Энергосбережение (30 кадр/с)" },
            MenuFront = { "뒤에 깔린 최대화 창은 무시", "Ignore maximized windows in the background", "背後の最大化ウィンドウを無視", "Ignorer les fenêtres agrandies en arrière-plan", "忽略后面的最大化窗口", "Не учитывать развёрнутые окна на заднем плане" },
            MenuClear = { "쌓인 눈 모두 치우기", "Clear all settled snow", "積もった雪をすべて片付ける", "Déblayer toute la neige", "清除所有积雪", "Убрать весь накопившийся снег" },
            MenuPause = { "일시 정지", "Pause", "一時停止", "Pause", "暂停", "Пауза" },
            MenuExit = { "종료", "Exit", "終了", "Quitter", "退出", "Выход" };
    }
}
