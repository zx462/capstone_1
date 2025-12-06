using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using TMPro;

public class WebCamController : MonoBehaviour
{
    [Header("전용 전체화면 패널")]
    public GameObject cameraFullScreenPanel;
    public RawImage fullFeed;
    public RectTransform fullFeedRect;
    public GameObject guideUI;
    [Header("메시지 그룹 (새로 만든 것)")]
    public GameObject messageGroup;  // MessageGroup 오브젝트
    public TextMeshProUGUI guideText; // 그 안의 GuideText
    [Header("오버레이")]
    public GameObject overlayArea;    // OverlayArea 오브젝트
    [Header("로딩 UI")]
    public GameObject loadingPanel; 
    public Transform spinnerIcon;   

    [Header("결과 보여줄 곳")]
    public RawImage resultPhotoDisplay;

    [Header("연결")]
    public RegisterViewController viewCtrl;
    public ServerConnector server;

    private WebCamTexture camTexture;
    private bool isPreviewing = false;

    // 1. 카메라 켜기
    public void OpenCamera()
    {
        Debug.Log("[WebCam] OpenCamera 호출됨");
        cameraFullScreenPanel.SetActive(true);
        Debug.Log($"[WebCam] CameraFullScreen 활성화: {cameraFullScreenPanel.activeSelf}");
        guideUI.SetActive(true);
        loadingPanel.SetActive(false);

        // ★ 메시지 그룹과 오버레이도 켜기
        if (messageGroup != null) messageGroup.SetActive(true);
        if (overlayArea != null) overlayArea.SetActive(true);

        // ★ 기본 안내 멘트 설정
        if (guideText != null)
        {
            guideText.text = "배경은 위쪽에 두고,\n십자가는 물건에 정확히 맞춰서 찍어주세요";
            guideText.color = Color.white;
        }

        StartPreview();
    }

    void StartPreview()
    {
        // ★ 고해상도 카메라 설정 (1920x1080 요청, 기기가 지원하는 가장 가까운 해상도 적용)
        camTexture = new WebCamTexture(WebCamTexture.devices[0].name, 1920, 1080, 30);
        fullFeed.texture = camTexture;
        camTexture.Play();
        isPreviewing = true;

        Debug.Log($"카메라 해상도: {camTexture.width}x{camTexture.height}");
    }

    // 2. 카메라 끄기 & UI 리셋 (필수 함수)
    void StopCamera()
    {
        Debug.Log("[WebCam] StopCamera 호출됨");
        if (camTexture != null && camTexture.isPlaying)
        {
            camTexture.Stop();
        }
        isPreviewing = false;

        if (cameraFullScreenPanel != null) cameraFullScreenPanel.SetActive(false);
    }

    public void ResetUI()
    {
        Debug.Log("[WebCam] ResetUI 호출됨");
        StopCamera();
        if (loadingPanel != null) loadingPanel.SetActive(false);
        if (guideUI != null) guideUI.SetActive(true);
        if (cameraFullScreenPanel != null) cameraFullScreenPanel.SetActive(false);
    }

    void Update()
    {
        // 회전 및 반전 처리
        if (isPreviewing && camTexture != null && camTexture.width > 16)
        {
            float angle = camTexture.videoRotationAngle;
            bool isMirrored = camTexture.videoVerticallyMirrored;

            // 회전 적용
            fullFeedRect.localEulerAngles = new Vector3(0, 0, -angle);

            // 반전 처리
            if (isMirrored)
            {
                fullFeed.uvRect = new Rect(0, 1, 1, -1);
            }
            else
            {
                fullFeed.uvRect = new Rect(0, 0, 1, 1);
            }

            // 화면 크기에 맞게 비율 조절
            float videoRatio;
            if (angle == 90 || angle == 270)
            {
                videoRatio = (float)camTexture.height / (float)camTexture.width;
            }
            else
            {
                videoRatio = (float)camTexture.width / (float)camTexture.height;
            }

            // ★ 화면 전체 크기 기준으로 비율 유지하며 꽉 채우기 (Fill 방식)
            float screenWidth = Screen.width;
            float screenHeight = Screen.height;
            float screenRatio = screenWidth / screenHeight;

            if (videoRatio > screenRatio)
            {
                // 비디오가 더 넓음 - 세로를 화면에 맞추고 가로는 넘침
                float height = screenHeight;
                float width = height * videoRatio;
                fullFeedRect.sizeDelta = new Vector2(width, height);
            }
            else
            {
                // 비디오가 더 좁음 - 가로를 화면에 맞추고 세로는 넘침
                float width = screenWidth;
                float height = width / videoRatio;
                fullFeedRect.sizeDelta = new Vector2(width, height);
            }
        }

        // 로딩 아이콘 회전
        if (loadingPanel.activeSelf && spinnerIcon != null)
        {
            spinnerIcon.Rotate(0, 0, -200 * Time.deltaTime);
        }
    }

    // 3. 셔터 버튼 클릭
    public void OnShutterClick()
    {
        if (isPreviewing)
        {
            StartCoroutine(CaptureProcess());
        }
    }

    IEnumerator CaptureProcess()
    {
        yield return new WaitForEndOfFrame();

        // 캡처
        Texture2D originalPhoto = new Texture2D(camTexture.width, camTexture.height);
        originalPhoto.SetPixels(camTexture.GetPixels());
        originalPhoto.Apply();

        // ★ 90도 반시계방향 회전 적용
        Texture2D rotatedPhoto = RotateTexture90CCW(originalPhoto);

        // 카메라 정지
        if (camTexture != null) camTexture.Stop();
        isPreviewing = false;

        // ★ [상태 변경] 로딩 중에는 메시지와 오버레이 숨기기
        messageGroup.SetActive(false);
        if (overlayArea != null) overlayArea.SetActive(false);
        loadingPanel.SetActive(true);

        // 리사이징 및 전송 (회전된 이미지 사용)
        Texture2D resizedPhoto = ResizeTexture(rotatedPhoto, rotatedPhoto.width / 2, rotatedPhoto.height / 2);

        // ★ 십자가 위치 계산 (SAHI용 픽셀 좌표)
        // 십자가 UI: 앵커 (0.5, 0.5), Pos Y = -400 → 화면 중앙에서 400픽셀 아래
        // 이미지 좌표계: 좌상단이 (0,0), Y는 아래로 증가
        float crosshairX = resizedPhoto.width / 2f;  // 가로는 정중앙
        // 세로: 중앙 + (UI offset을 이미지 비율로 변환)
        // UI 캔버스 높이 기준 offset을 이미지 높이 비율로 변환
        float uiOffsetY = 400f;  // 십자가의 Pos Y (음수면 아래쪽)
        float canvasHeight = 1792f;  // 캔버스 참조 해상도 높이 (Canvas Scaler 기준)
        float offsetRatio = uiOffsetY / canvasHeight;
        float crosshairY = (resizedPhoto.height / 2f) + (offsetRatio * resizedPhoto.height);
        Debug.Log($"[WebCam] 십자가 좌표: ({crosshairX}, {crosshairY}) / 최종 이미지: {resizedPhoto.width}x{resizedPhoto.height}");

        // ★ 서버로부터 앵커 좌표와 prefix까지 함께 받아오기
        StartCoroutine(server.SendImage(resizedPhoto, crosshairX, crosshairY, (isSuccess, name, color, finalImage, imageUrl, anchorX, anchorY, anchorZ, prefix) =>
        {
            loadingPanel.SetActive(false); // 로딩 끝

            if (isSuccess)
            {
                // 성공 -> 다음 화면
                cameraFullScreenPanel.SetActive(false);
                Texture2D imageToShow = (finalImage != null) ? finalImage : rotatedPhoto;
                resultPhotoDisplay.texture = imageToShow;
                // ★ RegisterViewController로 앵커 좌표 + prefix 전달
                viewCtrl.OnPhotoTaken(name, color, imageToShow, imageUrl, anchorX, anchorY, anchorZ, prefix);

                // ★ 메모리 해제: 사용하지 않는 텍스처 정리
                if (finalImage != null)
                {
                    // finalImage를 사용하면 rotatedPhoto는 필요 없음
                    Destroy(rotatedPhoto);
                }
                Destroy(originalPhoto);
                Destroy(resizedPhoto);
            }
            else
            {
                // 실패 -> 에러 메시지 띄우기
                // ★ 메모리 해제
                Destroy(originalPhoto);
                Destroy(rotatedPhoto);
                Destroy(resizedPhoto);

                StartCoroutine(ShowFailureMessage());
            }
        }));
    }
    // ★ 실패 시 메시지 연출
    IEnumerator ShowFailureMessage()
    {
        // 메시지 그룹과 오버레이 다시 켜기
        messageGroup.SetActive(true);
        if (overlayArea != null) overlayArea.SetActive(true);

        // 빨간색 에러 문구로 변경
        guideText.text = "인식 실패!\n다시 촬영해주세요.";
        guideText.color = new Color(1f, 0.3f, 0.3f); // 빨강

        // 카메라 다시 켜기
        StartPreview();

        // 2초 대기
        yield return new WaitForSeconds(2.0f);

        // 원래 문구로 복구
        guideText.text = "배경은 위쪽에 두고,\n십자가는 물건에 정확히 맞춰서 찍어주세요";
        guideText.color = Color.white;
    }

    Texture2D ResizeTexture(Texture2D source, int newWidth, int newHeight)
    {
        source.filterMode = FilterMode.Bilinear;
        RenderTexture rt = RenderTexture.GetTemporary(newWidth, newHeight);
        rt.filterMode = FilterMode.Bilinear;
        RenderTexture.active = rt;
        Graphics.Blit(source, rt);
        Texture2D nTex = new Texture2D(newWidth, newHeight);
        nTex.ReadPixels(new Rect(0, 0, newWidth, newHeight), 0, 0);
        nTex.Apply();
        RenderTexture.active = null;
        RenderTexture.ReleaseTemporary(rt);
        return nTex;
    }

    // ★ 90도 반시계방향 회전 함수
    Texture2D RotateTexture90CCW(Texture2D source)
    {
        int width = source.width;
        int height = source.height;

        // 회전 후 가로/세로가 바뀜
        Texture2D rotated = new Texture2D(height, width);
        Color[] pixels = source.GetPixels();
        Color[] rotatedPixels = new Color[pixels.Length];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // 반시계방향 90도 회전: (x, y) -> (y, width - 1 - x)
                int srcIndex = y * width + x;
                int dstX = y;
                int dstY = width - 1 - x;
                int dstIndex = dstY * height + dstX;
                rotatedPixels[dstIndex] = pixels[srcIndex];
            }
        }

        rotated.SetPixels(rotatedPixels);
        rotated.Apply();
        return rotated;
    }
}