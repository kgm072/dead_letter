using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeadLetter.Endings
{
    // Two static documents. The ending flow owns timing and scene transition.
    public sealed class EndingCreditsController : MonoBehaviour
    {
        private static readonly Color Ink = Hex(0x28251F);
        private static readonly Color SoftInk = Hex(0x49443A);
        private static readonly Color RuleInk = Hex(0x514A3E);
        private static readonly Color StampInk = Hex(0x84392F);
        private CanvasGroup[] pages;
        private RectTransform[] sheets;
        private TMP_FontAsset serif;
        private TMP_FontAsset fallback;

        public void Build(TMP_FontAsset fallbackFont)
        {
            fallback = fallbackFont;
            Font source = Resources.Load<Font>("DeadLetter/UIFonts/NotoSerifKR-Regular");
            serif = source != null ? TMP_FontAsset.CreateFontAsset(source) : fallback;
            if (serif != null && serif != fallback && fallback != null)
            {
                if (serif.fallbackFontAssetTable == null)
                    serif.fallbackFontAssetTable = new List<TMP_FontAsset>();
                serif.fallbackFontAssetTable.Add(fallback);
            }

            var root = (RectTransform)transform;
            Stretch(root);
            Image backdrop = Add<Image>(transform, "BlackBackground");
            Stretch(backdrop.rectTransform);
            backdrop.color = Hex(0x101010);
            backdrop.raycastTarget = false;

            pages = new CanvasGroup[2];
            sheets = new RectTransform[2];
            BuildPage(0, "Page01_DevelopmentTeam", BuildDevelopment);
            BuildPage(1, "Page02_AdditionalCredits", BuildAdditional);
            Hide();
        }

        private void BuildPage(int index, string name, System.Action<Transform> content)
        {
            var page = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            page.transform.SetParent(transform, false);
            RectTransform sheet = page.GetComponent<RectTransform>();
            sheet.anchorMin = sheet.anchorMax = sheet.pivot = new Vector2(.5f, .5f);
            sheet.sizeDelta = new Vector2(760, 1000);
            sheets[index] = sheet;
            pages[index] = page.GetComponent<CanvasGroup>();
            pages[index].blocksRaycasts = false;
            pages[index].interactable = false;

            Texture2D paper = Resources.Load<Texture2D>("DeadLetter/Ending/CreditsPaper");
            if (paper == null) paper = Resources.Load<Texture2D>("DeadLetter/UITex/paper_gray");
            RawImage shadow = Add<RawImage>(sheet, "PaperShadow");
            Stretch(shadow.rectTransform);
            shadow.rectTransform.anchoredPosition = new Vector2(10, -10);
            shadow.texture = paper;
            shadow.color = new Color(0f, 0f, 0f, .48f);
            shadow.raycastTarget = false;
            RawImage background = Add<RawImage>(sheet, "PaperBackground");
            Stretch(background.rectTransform);
            background.texture = paper;
            background.color = Color.white;
            background.raycastTarget = false;

            Texture2D circle = Resources.Load<Texture2D>("DeadLetter/UITex/circle");
            RawImage hole = Add<RawImage>(sheet, "PunchHole");
            Place(hole.rectTransform, 358, 28, 44, 44);
            hole.texture = circle;
            hole.color = Hex(0x101010);
            hole.raycastTarget = false;
            content(sheet);
        }

        private void BuildDevelopment(Transform sheet)
        {
            Label(sheet, "DocumentNumber", "No. 01", 70, 64, 180, 32, 20, SoftInk, TextAlignmentOptions.Left);
            Label(sheet, "GameTitle", "DEAD LETTER", 76, 139, 608, 72, 56, Ink, TextAlignmentOptions.Center, 7);
            Rule(sheet, "TitleDivider", 200, 222, 360);
            Label(sheet, "PageTitle", "DEVELOPMENT TEAM", 100, 238, 560, 42, 34, Ink);

            Cell(sheet, "GameDesign", 66, 310, "GAME DESIGN", "게임 기획", "구권모");
            Cell(sheet, "Programming", 396, 310, "PROGRAMMING", "프로그래밍", "구권모");
            Cell(sheet, "StoryDesign", 66, 470, "STORY DESIGN", "스토리 기획", "김동빈");
            Cell(sheet, "EnvironmentArt", 396, 470, "ENVIRONMENT ART", "맵 그래픽", "김준휘 · 안은지");
            Cell(sheet, "CharacterArt", 66, 630, "CHARACTER ART", "캐릭터 그래픽", "김준휘 · 안은지");
            Cell(sheet, "Animation", 396, 630, "ANIMATION", "애니메이션", "김준휘");

            Rule(sheet, "FooterDivider", 105, 846, 550);
            Label(sheet, "FooterText", "2026 · HOSEO UNIVERSITY", 95, 866, 570, 34, 18, SoftInk);
        }

        private void BuildAdditional(Transform sheet)
        {
            Label(sheet, "DocumentNumber", "No. 02", 70, 64, 180, 32, 20, SoftInk, TextAlignmentOptions.Left);
            Label(sheet, "PageTitle", "ADDITIONAL CREDITS", 75, 145, 610, 66, 34, Ink, TextAlignmentOptions.Center, 3);
            Rule(sheet, "TitleDivider", 140, 222, 480);

            Cell(sheet, "UiUxDesign", 66, 266, "UI / UX DESIGN", "UI/UX 디자인", "안은지");
            Cell(sheet, "SoundDesign", 396, 266, "SOUND DESIGN", "사운드", "김동빈");
            Cell(sheet, "QualityAssurance", 66, 407, "QUALITY ASSURANCE", "QA 및 검수", "DEAD LETTER TEAM");
            Cell(sheet, "Playtesters", 396, 407, "PLAYTESTERS", "플레이테스터", "게임소프트웨어학과 26학번");

            Rule(sheet, "SpecialThanksDivider", 100, 562, 560);
            Label(sheet, "SpecialThanksTitle", "SPECIAL THANKS", 100, 584, 560, 44, 28, Ink);
            Label(sheet, "ProfessorName", "권용준 교수님", 100, 639, 560, 48, 34, Ink);
            Label(sheet, "UniversityName", "호서대학교 게임소프트웨어학과", 100, 687, 560, 38, 22, SoftInk);
            Rule(sheet, "ThankYouDivider", 100, 754, 560);
            Label(sheet, "ThankYouText", "플레이해 주셔서 감사합니다.", 100, 774, 560, 48, 28, Ink);
            Label(sheet, "FooterText", "DEAD LETTER · 2026", 125, 825, 510, 32, 18, SoftInk);

            var stamp = new GameObject("EndOfWorkStamp", typeof(RectTransform));
            stamp.transform.SetParent(sheet, false);
            RectTransform rect = stamp.GetComponent<RectTransform>();
            Place(rect, 516, 868, 180, 74);
            rect.localRotation = Quaternion.Euler(0, 0, -12);
            Border(stamp.transform, "StampBorder", 180, 74, 3, new Color(StampInk.r, StampInk.g, StampInk.b, .78f));
            Label(stamp.transform, "StampText", "근무 종료", 7, 8, 166, 58, 29, StampInk);
        }

        private void Cell(Transform sheet, string name, float x, float y, string english, string korean, string person)
        {
            var cell = new GameObject(name, typeof(RectTransform));
            cell.transform.SetParent(sheet, false);
            Place(cell.GetComponent<RectTransform>(), x, y, 298, 126);
            Label(cell.transform, "EnglishRole", english, 0, 0, 298, 31, 22, Ink);
            Label(cell.transform, "KoreanRole", korean, 0, 35, 298, 29, 22, SoftInk);
            Label(cell.transform, "Name", person, 0, 71, 298, 46, 30, Ink);
        }

        private TextMeshProUGUI Label(Transform parent, string name, string value, float x, float y,
            float width, float height, float size, Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center, float spacing = 0)
        {
            TextMeshProUGUI label = Add<TextMeshProUGUI>(parent, name);
            Place(label.rectTransform, x, y, width, height);
            label.text = value;
            label.font = serif != null ? serif : fallback;
            label.fontSize = size;
            label.enableAutoSizing = true;
            label.fontSizeMin = 16;
            label.fontSizeMax = size;
            label.alignment = alignment;
            label.color = color;
            label.characterSpacing = spacing;
            label.raycastTarget = false;
            return label;
        }

        private static void Rule(Transform parent, string name, float x, float y, float width)
        {
            Image rule = Add<Image>(parent, name);
            Place(rule.rectTransform, x, y, width, 1.5f);
            rule.color = RuleInk;
            rule.raycastTarget = false;
        }

        private static void Border(Transform parent, string name, float width, float height, float thickness, Color color)
        {
            RulePart(parent, name + " Top", 0, 0, width, thickness, color);
            RulePart(parent, name + " Bottom", 0, height - thickness, width, thickness, color);
            RulePart(parent, name + " Left", 0, 0, thickness, height, color);
            RulePart(parent, name + " Right", width - thickness, 0, thickness, height, color);
        }

        private static void RulePart(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            Image image = Add<Image>(parent, name);
            Place(image.rectTransform, x, y, w, h);
            image.color = color;
            image.raycastTarget = false;
        }

        private static T Add<T>(Transform parent, string name) where T : Component
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(T));
            child.transform.SetParent(parent, false);
            return child.GetComponent<T>();
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static Color Hex(uint rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);

        private void FitScreen()
        {
            var canvasRect = transform.parent as RectTransform;
            if (canvasRect == null) return;
            float fit = Mathf.Min(1f, Mathf.Min((canvasRect.rect.width - 48f) / 760f,
                (canvasRect.rect.height - 48f) / 1000f));
            for (int i = 0; i < sheets.Length; i++) sheets[i].localScale = Vector3.one * Mathf.Max(.1f, fit);
        }

        public void ShowPreview(int index)
        {
            FitScreen();
            gameObject.SetActive(true);
            for (int i = 0; i < pages.Length; i++) pages[i].alpha = i == index ? 1 : 0;
        }

        public void Hide()
        {
            if (pages != null) foreach (CanvasGroup page in pages) page.alpha = 0;
            gameObject.SetActive(false);
        }

        public IEnumerator Play(float fadeSeconds, float holdSeconds)
        {
            FitScreen();
            gameObject.SetActive(true);
            for (int i = 0; i < pages.Length; i++)
            {
                CanvasGroup page = pages[i];
                yield return Fade(page, 0, 1, fadeSeconds);
                yield return new WaitForSecondsRealtime(holdSeconds);
                yield return Fade(page, 1, 0, fadeSeconds);
            }
            Hide();
        }

        private static IEnumerator Fade(CanvasGroup group, float from, float to, float duration)
        {
            float elapsed = 0;
            duration = Mathf.Max(.01f, duration);
            while (elapsed < duration)
            {
                group.alpha = Mathf.Lerp(from, to, elapsed / duration);
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            group.alpha = to;
        }
    }
}
