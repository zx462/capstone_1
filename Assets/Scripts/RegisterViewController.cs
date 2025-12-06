using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System.Collections.Generic; // 리스트 사용을 위해 필수!

public class RegisterViewController : MonoBehaviour
{
    [Header("화면 그룹 (켜고 끌 것들)")]
    public GameObject cameraFrame; // 1. 초기 화면 (촬영 버튼)
    public GameObject inputGroup;  // 2. 결과 입력 화면 (폼)
    public GameObject successPopup; // ★ [추가] "등록 완료" 팝업창

    [Header("입력 필드")]
    public TMP_InputField nameField;
    public TMP_InputField colorField;
    public TMP_InputField descriptionField;
    public RawImage photoDisplay;  

    [Header("매니저 연결")]
    public WebCamController webCamController;
    public ServerConnector server; 
    public UIManager uiManager; // ★ [추가] 메인으로 돌아가기 위해 필요

    // 서버에서 받은 이미지 URL을 임시 저장할 변수
    private string currentServerImageUrl = "";

    // ★ 서버에서 받은 앵커 좌표 및 prefix를 저장할 변수
    private float currentAnchorX = 0f;
    private float currentAnchorY = 0f;
    private float currentAnchorZ = 0f;
    private string currentPrefix = "";

    private void OnEnable()
    {
        ResetView(false); // 처음 진입 시에는 카메라 리셋하지 않음
    }

    // 초기화 함수
    public void ResetView(bool resetCamera = true)
    {
        Debug.Log("화면 초기화 시작");

        if(cameraFrame != null) cameraFrame.SetActive(true);
        if(inputGroup != null) inputGroup.SetActive(false);
        if(successPopup != null) successPopup.SetActive(false); // ★ 팝업도 숨기기

        if(nameField != null) nameField.text = "";
        if(colorField != null) colorField.text = "";
        if(descriptionField != null) descriptionField.text = "";

        // ★ [수정] resetCamera가 true일 때만 카메라 리셋
        if (resetCamera && webCamController != null) webCamController.ResetUI();

        currentServerImageUrl = "";
    }

    // 사진 찍은 후 실행되는 함수
    // ★ 앵커 좌표 + prefix까지 함께 전달받도록 확장
    public void OnPhotoTaken(string detectedName, string detectedColor, Texture2D photo, string imageUrl,
                             float anchorX, float anchorY, float anchorZ, string prefix)
    {
        Debug.Log($"결과 수신: {detectedName}, {detectedColor}, URL: {imageUrl}");

        // 1. 화면 전환
        if(cameraFrame != null) cameraFrame.SetActive(false);
        if(inputGroup != null) inputGroup.SetActive(true);

        // 2. 데이터 채워넣기
        if(nameField != null) nameField.text = detectedName;
        if(colorField != null) colorField.text = detectedColor;
        
        currentServerImageUrl = imageUrl;

        // ★ 위치 정보 및 prefix 저장
        currentAnchorX = anchorX;
        currentAnchorY = anchorY;
        currentAnchorZ = anchorZ;
        currentPrefix = prefix;

        // 3. 사진 표시
        if (photoDisplay == null)
        {
            Debug.LogError("🚨 비상! [Photo Display] 연결 안됨!");
            return;
        }

        if (photo != null)
        {
            photoDisplay.texture = photo;
            photoDisplay.color = Color.white;
            photoDisplay.uvRect = new Rect(0, 0, 1, 1);
            photoDisplay.gameObject.name = "Photo_Filled_Success";

            // ★ 비율 유지하며 표시 (Aspect Ratio Fit)
            AdjustImageAspectRatio(photoDisplay, photo.width, photo.height);

            LayoutRebuilder.ForceRebuildLayoutImmediate(inputGroup.GetComponent<RectTransform>());
            StartCoroutine(RefreshUI());
        }
    }

    // ★ 이미지 비율 유지 함수 (화면 가로의 60%에 맞춤)
    void AdjustImageAspectRatio(RawImage image, float imageWidth, float imageHeight)
    {
        RectTransform rect = image.GetComponent<RectTransform>();

        float imageRatio = imageWidth / imageHeight;

        // 화면 가로의 30%
        float targetWidth = Screen.width * 0.3f;
        float targetHeight = targetWidth / imageRatio;

        rect.sizeDelta = new Vector2(targetWidth, targetHeight);
    }

    // Register 버튼을 누르면 실행될 함수
    public void OnRegisterButtonClick()
    {
        // 1. 보낼 데이터 포장하기
        RegisterRequest req = new RegisterRequest();
        
        req.user_name = "User_1"; 
        req.image_url = currentServerImageUrl; 
        req.object_label = nameField.text;     
        
        // 색상은 리스트로 변환
        req.object_colors = new List<string>();
        req.object_colors.Add(colorField.text); 

        // ★ [추가] 상세 설명 입력칸의 내용을 담기!
        if (descriptionField != null)
        {
            req.description = descriptionField.text;
        }
        else
        {
            req.description = ""; // 비어있으면 빈 문자열
        }

        // 위치 정보는 서버에서 받은 값을 사용 (ServerConnector.RegisterItem에서 다시 세팅)
        // 여기서는 굳이 다시 넣지 않아도 되지만, 참고용으로 남겨두고 싶다면 아래 라인을 사용
        // req.anchor_x = currentAnchorX;
        // req.anchor_y = currentAnchorY;
        // req.anchor_z = currentAnchorZ;
        req.visibility = "visible";

        Debug.Log($"등록 요청: 이름={req.object_label}, 설명={req.description}"); // 로그로 확인

        // 2. 서버로 전송
        if (server != null)
        {
            // ★ 서버 등록 시에도 앵커 좌표와 prefix를 함께 전달
            StartCoroutine(server.RegisterItem(req, currentAnchorX, currentAnchorY, currentAnchorZ, currentPrefix, (isSuccess) => 
            {
                if (isSuccess)
                {
                    Debug.Log("🎉 최종 등록 완료!");
                    StartCoroutine(ProcessSuccessSequence());
                }
                else
                {
                    Debug.LogError("등록 실패...");
                }
            }));
        }
        else
        {
            Debug.LogError("ServerConnector가 연결되지 않았습니다!");
        }
    }

    // ★ [신규] 성공 시 팝업 띄우고 메인으로 이동하는 코루틴
    IEnumerator ProcessSuccessSequence()
    {
        // 1. 팝업 켜기
        if (successPopup != null) successPopup.SetActive(true);

        // 2. 1.5초 대기 (사용자가 읽을 시간)
        yield return new WaitForSeconds(1.5f);

        // 3. 팝업 끄기
        if (successPopup != null) successPopup.SetActive(false);

        // 4. 입력창들 초기화
        ResetView();

        // 5. 메인 화면으로 이동
        if (uiManager != null)
        {
            uiManager.BackToMain();
        }
        else
        {
            Debug.LogError("UIManager 연결이 안 되어 있습니다!");
        }
    }

    IEnumerator RefreshUI()
    {
        photoDisplay.gameObject.SetActive(false);
        yield return null; 
        photoDisplay.gameObject.SetActive(true);
    }
}