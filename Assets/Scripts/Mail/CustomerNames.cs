namespace DeadLetter.Mail
{
    /// <summary>
    /// 화면에 보이는 민원인 이름. QA: '익사자', '음주운전', '부실공사'처럼 이름에서 사인(死因)이 바로 드러나지 않게.
    /// 이름을 바꾸고 싶으면 여기 한 곳만 고치면 됨 (내부 구분값 drunk_driver 등은 그대로).
    /// </summary>
    public static class CustomerNames
    {
        public const string Mascot = "인형탈";
        public const string DrunkDriver = "직장인";
        public const string ModelStudent = "모범생";
        public const string BadConstruction = "노동자";
        public const string Drowned = "불량한 학생";
    }
}
